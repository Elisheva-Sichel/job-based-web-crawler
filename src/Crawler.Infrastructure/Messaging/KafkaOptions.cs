namespace Crawler.Infrastructure.Messaging;

public sealed class KafkaOptions
{
    public const string SectionName = "Kafka";

    public string BootstrapServers { get; set; } = "localhost:9092";

    public string GroupId { get; set; } = "crawl-worker";

    public string JobsTopic { get; set; } = "crawl-jobs";

    public string RetryTopic { get; set; } = "crawl-jobs-retry";

    public string DeadLetterTopic { get; set; } = "crawl-jobs-dlq";
}
