namespace Crawler.Worker;

public sealed class CrawlOptions
{
    public const string SectionName = "Crawl";

    /// <summary>Pages fetched in parallel within one job.</summary>
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>Timeout of a single HTTP attempt.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;

    /// <summary>In-process HTTP retries per page for transient errors (timeouts, 5xx, 408, 429, network).</summary>
    public int HttpRetryCount { get; set; } = 2;

    /// <summary>Message-level attempts per job (first delivery + retries via the retry topic) before the DLQ.</summary>
    public int MaxJobAttempts { get; set; } = 3;

    /// <summary>Backoff for the retry topic: base * 2^(attempt-1) → 5s, 10s, ...</summary>
    public int RetryBaseDelaySeconds { get; set; } = 5;

    /// <summary>HTML bodies larger than this are truncated (links in the first part are still used).</summary>
    public int MaxResponseBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>Safety net for one job. Must stay below Kafka max.poll.interval.ms (20 min).</summary>
    public int MaxJobDurationMinutes { get; set; } = 15;

    /// <summary>How often a running crawl checks whether the job was canceled.</summary>
    public int CancellationPollMilliseconds { get; set; } = 2000;

    public string UserAgent { get; set; } = "JobCrawler/1.0";
}
