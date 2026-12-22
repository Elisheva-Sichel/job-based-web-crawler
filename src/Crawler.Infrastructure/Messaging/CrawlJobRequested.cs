using Crawler.Domain.Jobs;

namespace Crawler.Infrastructure.Messaging;

/// <summary>
/// Message on crawl-jobs (and crawl-jobs-retry). Kafka key = JobId, so all messages of a job keep their order.
/// The database row is the source of truth; the message carries the job parameters so it is self-describing
/// in Kafka UI / the DLQ, but the worker always re-reads the job.
/// </summary>
public sealed record CrawlJobRequested
{
    public const string MessageType = "crawl.job.requested";
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Unique per publish (a retry gets a new one); useful for tracing duplicates.</summary>
    public Guid MessageId { get; init; }

    public Guid JobId { get; init; }

    public string Url { get; init; } = string.Empty;

    public int MaxDepth { get; init; }

    public int MaxPages { get; init; }

    public string CorrelationId { get; init; } = string.Empty;

    public DateTimeOffset RequestedAt { get; init; }

    /// <summary>1 for the first delivery; incremented each time the worker re-publishes to the retry topic.</summary>
    public int Attempt { get; init; } = 1;

    /// <summary>Set on retries: the worker does not process the message before this time (backoff).</summary>
    public DateTimeOffset? NotBefore { get; init; }

    /// <summary>Why the previous attempt failed (retries only).</summary>
    public string? LastError { get; init; }

    public static CrawlJobRequested For(CrawlJob job, string correlationId, DateTimeOffset now) => new()
    {
        MessageId = Guid.NewGuid(),
        JobId = job.Id,
        Url = job.Url,
        MaxDepth = job.MaxDepth,
        MaxPages = job.MaxPages,
        CorrelationId = correlationId,
        RequestedAt = now,
    };

    public CrawlJobRequested NextAttempt(TimeSpan delay, string error, DateTimeOffset now) => this with
    {
        MessageId = Guid.NewGuid(),
        Attempt = Attempt + 1,
        NotBefore = now + delay,
        LastError = error,
    };
}
