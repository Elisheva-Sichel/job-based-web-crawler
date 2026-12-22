using Crawler.Domain.Jobs;

namespace Crawler.Infrastructure.Messaging;

internal sealed class KafkaCrawlJobQueue(IKafkaPublisher publisher, KafkaOptions options, TimeProvider time) : ICrawlJobQueue
{
    public Task EnqueueAsync(CrawlJob job, string correlationId, CancellationToken ct)
    {
        var message = CrawlJobRequested.For(job, correlationId, time.GetUtcNow());
        return publisher.PublishAsync(
            options.JobsTopic,
            key: job.Id.ToString(),
            value: MessageSerializer.Serialize(message),
            headers: CrawlJobHeaders(message),
            ct);
    }

    internal static Dictionary<string, string> CrawlJobHeaders(CrawlJobRequested message) => new()
    {
        [MessageHeaders.MessageType] = CrawlJobRequested.MessageType,
        [MessageHeaders.SchemaVersion] = message.SchemaVersion.ToString(),
        [MessageHeaders.CorrelationId] = message.CorrelationId,
        [MessageHeaders.Attempt] = message.Attempt.ToString(),
    };
}
