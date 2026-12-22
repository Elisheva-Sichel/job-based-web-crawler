namespace Crawler.Domain.Jobs;

/// <summary>Hands a created job to the workers (Kafka in production).</summary>
public interface ICrawlJobQueue
{
    Task EnqueueAsync(CrawlJob job, string correlationId, CancellationToken ct);
}
