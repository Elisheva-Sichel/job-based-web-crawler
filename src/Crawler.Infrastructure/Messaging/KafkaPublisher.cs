using System.Text;
using Confluent.Kafka;

namespace Crawler.Infrastructure.Messaging;

public static class MessageHeaders
{
    public const string MessageType = "message-type";
    public const string SchemaVersion = "schema-version";
    public const string CorrelationId = "correlation-id";
    public const string Attempt = "attempt";
    public const string DeadLetterReason = "dlq-reason";
    public const string OriginalTopic = "original-topic";
    public const string OriginalPartition = "original-partition";
    public const string OriginalOffset = "original-offset";
}

public interface IKafkaPublisher
{
    /// <summary>Waits for the broker acknowledgement (acks=all); throws if the message could not be stored.</summary>
    Task PublishAsync(string topic, string key, string value, IReadOnlyDictionary<string, string> headers, CancellationToken ct);
}

/// <summary>One shared, thread-safe producer per process. Idempotent producer: broker-side retries never duplicate a message.</summary>
internal sealed class KafkaPublisher : IKafkaPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaPublisher(KafkaOptions options)
    {
        var config = new ProducerConfig
        {
            BootstrapServers = options.BootstrapServers,
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = 10_000, // fail fast to the caller instead of buffering for minutes
            ClientId = $"crawler-{Environment.MachineName}",
        };
        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public async Task PublishAsync(string topic, string key, string value, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var kafkaHeaders = new Headers();
        foreach (var (name, headerValue) in headers)
        {
            kafkaHeaders.Add(name, Encoding.UTF8.GetBytes(headerValue));
        }

        await _producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = value, Headers = kafkaHeaders }, ct);
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }
}
