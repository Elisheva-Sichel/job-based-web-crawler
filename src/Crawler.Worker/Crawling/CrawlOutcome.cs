namespace Crawler.Worker.Crawling;

public abstract record CrawlOutcome
{
    public sealed record Completed(int PagesProcessed, bool PageLimitReached) : CrawlOutcome;

    /// <summary>Permanent failure of the job (root page 4xx, time limit). Not retried.</summary>
    public sealed record Failed(string Reason) : CrawlOutcome;

    public sealed record Canceled : CrawlOutcome;
}

/// <summary>A failure worth retrying the whole job for later (root page unreachable, 5xx, timeout).</summary>
public sealed class TransientCrawlException(string message) : Exception(message);
