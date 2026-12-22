using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Observability;
using Crawler.Worker.Processing;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Messaging;

/// <summary>
/// Consumes crawl-jobs and crawl-jobs-retry with manual commits (at-least-once):
/// the offset is committed only after the message was fully handled — processed, re-published
/// to the retry topic, or sent to the DLQ. A crash in between redelivers the message, and the
/// processor is idempotent.
///
///  transient failure, attempts left  → crawl-jobs-retry (attempt+1, NotBefore = now + backoff)
///  transient failure, no attempts    → crawl-jobs-dlq, job Failed
///  permanent failure / poison        → crawl-jobs-dlq (original payload + reason headers), job Failed if known
/// </summary>
public sealed class CrawlJobConsumer(
    KafkaOptions kafka,
    IOptions<CrawlOptions> crawlOptions,
    CrawlJobProcessor processor,
    IKafkaPublisher publisher,
    TimeProvider time,
    ILogger<CrawlJobConsumer> logger) : BackgroundService
{
    // Waiting happens inside the poll loop, so wait + MaxJobDurationMinutes (15) must stay below max.poll.interval (20).
    private static readonly TimeSpan MaxBackoffWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan HandlerFailurePause = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ConsumeErrorPause = TimeSpan.FromSeconds(1);

    private readonly CrawlOptions _crawl = crawlOptions.Value;

    // Consume() blocks, so the loop gets its own long-running thread instead of a pool thread.
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => ConsumeLoopAsync(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task ConsumeLoopAsync(CancellationToken ct)
    {
        using var consumer = BuildConsumer();
        consumer.Subscribe([kafka.JobsTopic, kafka.RetryTopic]);
        logger.LogInformation("Consuming {JobsTopic} and {RetryTopic} as group {GroupId}", kafka.JobsTopic, kafka.RetryTopic, kafka.GroupId);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await TryConsumeAsync(consumer, ct);
                if (result?.Message is null)
                {
                    continue;
                }

                try
                {
                    await HandleAsync(result, ct);
                    consumer.Commit(result);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Could not even retry or dead-letter (e.g. Kafka down), or the commit failed.
                    // Do not commit; rewind and try again shortly. Handling is idempotent.
                    logger.LogError(ex, "Handling {TopicPartitionOffset} failed; will retry", result.TopicPartitionOffset);
                    TrySeek(consumer, result.TopicPartitionOffset);
                    await Task.Delay(HandlerFailurePause, time, ct);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown. An in-flight message is not committed and will be redelivered.
        }
        catch (Exception ex)
        {
            // Only fatal errors get here (e.g. a fatal Kafka error). Stopping the process is the honest outcome:
            // the host shuts down and Docker (restart: unless-stopped) starts a fresh worker with a new consumer.
            logger.LogCritical(ex, "Consumer loop stopped by a fatal error; the worker will exit and be restarted");
            throw;
        }
        finally
        {
            try
            {
                consumer.Close(); // leave the group cleanly so partitions are reassigned at once
            }
            catch (KafkaException ex)
            {
                logger.LogWarning(ex, "Could not leave the consumer group cleanly");
            }
        }
    }

    /// <summary>
    /// Non-fatal consume errors (broker unavailable, partition leader moving, an unreadable record) are logged
    /// and consumption continues; librdkafka recovers by itself. Fatal errors are rethrown to stop the worker.
    /// </summary>
    private async Task<ConsumeResult<string, string>?> TryConsumeAsync(IConsumer<string, string> consumer, CancellationToken ct)
    {
        try
        {
            return consumer.Consume(ct);
        }
        catch (ConsumeException ex) when (!ex.Error.IsFatal)
        {
            logger.LogError(ex, "Kafka consume error {Code}: {Reason}; continuing", ex.Error.Code, ex.Error.Reason);
            await Task.Delay(ConsumeErrorPause, time, ct); // avoid a hot loop while the broker recovers
            return null;
        }
    }

    /// <summary>
    /// Seek throws if the partition was revoked by a rebalance in the meantime. That is fine: the new owner
    /// starts from the last committed offset, so the message is redelivered there.
    /// </summary>
    private void TrySeek(IConsumer<string, string> consumer, TopicPartitionOffset position)
    {
        try
        {
            consumer.Seek(position);
        }
        catch (KafkaException ex)
        {
            logger.LogWarning(ex, "Could not rewind to {TopicPartitionOffset}; it will be redelivered after the rebalance", position);
        }
    }

    private async Task HandleAsync(ConsumeResult<string, string> result, CancellationToken ct)
    {
        if (!TryParse(result.Message.Value, out var message, out var parseError))
        {
            await DeadLetterAsync(result, $"Poison message: {parseError}", ct);
            return;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            [CorrelationId.JobIdLogProperty] = message.JobId,
            [CorrelationId.LogProperty] = message.CorrelationId,
            ["Attempt"] = message.Attempt,
            ["MessageId"] = message.MessageId,
        });

        await WaitUntilDueAsync(message, ct);

        try
        {
            logger.LogInformation("Processing job from {Topic} (attempt {Attempt})", result.Topic, message.Attempt);
            await processor.ProcessAsync(message.JobId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (FailureClassifier.ShouldRetry(ex, message.Attempt, _crawl.MaxJobAttempts))
        {
            await RetryLaterAsync(message, ex, ct);
        }
        catch (Exception ex)
        {
            var reason = FailureClassifier.IsTransient(ex)
                ? $"Gave up after {message.Attempt} attempt(s): {ex.Message}"
                : $"Permanent failure: {ex.Message}";
            logger.LogError(ex, "Job failed permanently; sending message to the DLQ");
            await DeadLetterAsync(result, reason, ct);
            if (ex is not UnknownJobException)
            {
                await processor.TryMarkFailedAsync(message.JobId, reason);
            }
        }
    }

    private async Task RetryLaterAsync(CrawlJobRequested message, Exception ex, CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(_crawl.RetryBaseDelaySeconds * Math.Pow(2, message.Attempt - 1));
        var retry = message.NextAttempt(delay, ex.Message, time.GetUtcNow());

        logger.LogWarning(ex, "Transient failure; retrying as attempt {NextAttempt} in {Delay}", retry.Attempt, delay);
        await publisher.PublishAsync(kafka.RetryTopic, retry.JobId.ToString(), MessageSerializer.Serialize(retry), Headers(retry), ct);
    }

    private async Task DeadLetterAsync(ConsumeResult<string, string> result, string reason, CancellationToken ct)
    {
        // Original key and payload untouched (it may be unparseable), plus where it came from and why.
        var headers = result.Message.Headers?.ToDictionary(h => h.Key, h => Encoding.UTF8.GetString(h.GetValueBytes()))
                      ?? new Dictionary<string, string>();
        headers[MessageHeaders.DeadLetterReason] = reason.Length <= 1000 ? reason : reason[..1000];
        headers[MessageHeaders.OriginalTopic] = result.Topic;
        headers[MessageHeaders.OriginalPartition] = result.Partition.Value.ToString();
        headers[MessageHeaders.OriginalOffset] = result.Offset.Value.ToString();

        logger.LogWarning("Dead-lettering {TopicPartitionOffset}: {Reason}", result.TopicPartitionOffset, reason);
        await publisher.PublishAsync(kafka.DeadLetterTopic, result.Message.Key ?? string.Empty, result.Message.Value ?? string.Empty, headers, ct);
    }

    /// <summary>Backoff for retries: messages on the retry topic carry NotBefore.</summary>
    private async Task WaitUntilDueAsync(CrawlJobRequested message, CancellationToken ct)
    {
        if (message.NotBefore is not { } notBefore)
        {
            return;
        }

        var wait = notBefore - time.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            logger.LogDebug("Waiting {Wait} before retry", wait);
            await Task.Delay(wait < MaxBackoffWait ? wait : MaxBackoffWait, time, ct);
        }
    }

    /// <summary>Validates an incoming payload; false means poison message (goes to the DLQ without processing).</summary>
    public static bool TryParse(string? json, out CrawlJobRequested message, out string error)
    {
        message = null!;
        try
        {
            var parsed = string.IsNullOrWhiteSpace(json) ? null : MessageSerializer.Deserialize<CrawlJobRequested>(json);
            error = parsed switch
            {
                null => "empty payload",
                { SchemaVersion: not CrawlJobRequested.CurrentSchemaVersion } => $"unsupported schema version {parsed.SchemaVersion}",
                { JobId: var id } when id == Guid.Empty => "missing jobId",
                { Attempt: < 1 } => "invalid attempt",
                _ => string.Empty,
            };
            message = parsed!;
            return error.Length == 0;
        }
        catch (JsonException ex)
        {
            error = $"malformed JSON: {ex.Message}";
            return false;
        }
    }

    private static Dictionary<string, string> Headers(CrawlJobRequested message) => new()
    {
        [MessageHeaders.MessageType] = CrawlJobRequested.MessageType,
        [MessageHeaders.SchemaVersion] = message.SchemaVersion.ToString(),
        [MessageHeaders.CorrelationId] = message.CorrelationId,
        [MessageHeaders.Attempt] = message.Attempt.ToString(),
    };

    private IConsumer<string, string> BuildConsumer() =>
        new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = kafka.GroupId,
            ClientId = $"crawl-worker-{Environment.MachineName}",
            EnableAutoCommit = false,              // commit only after handling
            AutoOffsetReset = AutoOffsetReset.Earliest,
            MaxPollIntervalMs = (int)TimeSpan.FromMinutes(20).TotalMilliseconds, // > MaxJobDurationMinutes (15) + MaxBackoffWait (1)
            SessionTimeoutMs = 45_000,
            // Range balances partitions per topic, so with 3 workers each gets one crawl-jobs partition.
            // (CooperativeSticky balances the total across both topics and left a worker with no crawl-jobs partition.)
            PartitionAssignmentStrategy = PartitionAssignmentStrategy.Range,
        })
        .SetErrorHandler((_, error) => logger.Log(error.IsFatal ? LogLevel.Critical : LogLevel.Warning, "Kafka error: {Reason}", error.Reason))
        .Build();
}
