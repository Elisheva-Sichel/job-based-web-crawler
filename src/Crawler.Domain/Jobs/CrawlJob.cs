using Crawler.Domain.Urls;

namespace Crawler.Domain.Jobs;

public sealed class CrawlJob
{
    public const int DefaultMaxDepth = 2;
    public const int MaxAllowedDepth = 5;
    public const int DefaultMaxPages = 200;
    public const int MaxFailureReasonLength = 1000;

    private CrawlJob()
    {
        // For EF Core.
    }

    public Guid Id { get; private set; }

    /// <summary>Normalized initial URL.</summary>
    public string Url { get; private set; } = string.Empty;

    /// <summary>Host of <see cref="Url"/>; links to this host are "internal" for the Domain Link Ratio.</summary>
    public string StartingHost { get; private set; } = string.Empty;

    public int MaxDepth { get; private set; }

    public int MaxPages { get; private set; }

    public JobStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public string? FailureReason { get; private set; }

    /// <summary>Pages the worker has decided to visit so far (grows while the crawl discovers links).</summary>
    public int PagesDiscovered { get; private set; }

    /// <summary>Pages finished (crawled, failed or skipped).</summary>
    public int PagesProcessed { get; private set; }

    public bool IsTerminal => Status.IsTerminal();

    public static CrawlJob Create(string url, int? maxDepth, int maxPages, DateTimeOffset now)
    {
        var normalized = UrlNormalizer.Normalize(url)
            ?? throw new DomainValidationException("url", "Must be an absolute http or https URL.");

        var depth = maxDepth ?? DefaultMaxDepth;
        if (depth is < 0 or > MaxAllowedDepth)
        {
            throw new DomainValidationException("maxDepth", $"Must be between 0 and {MaxAllowedDepth}.");
        }

        if (maxPages < 1)
        {
            throw new DomainValidationException("maxPages", "Must be at least 1.");
        }

        return new CrawlJob
        {
            Id = Guid.NewGuid(),
            Url = normalized.Value,
            StartingHost = normalized.Host,
            MaxDepth = depth,
            MaxPages = maxPages,
            Status = JobStatus.Pending,
            CreatedAt = now,
        };
    }

    /// <summary>Idempotent: starting a job that is already running keeps the original start time (message redelivery).</summary>
    public void Start(DateTimeOffset now)
    {
        if (Status == JobStatus.Running)
        {
            return;
        }

        MoveTo(JobStatus.Running);
        StartedAt = now;
    }

    public void Complete(DateTimeOffset now)
    {
        MoveTo(JobStatus.Completed);
        CompletedAt = now;
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        MoveTo(JobStatus.Failed);
        FailureReason = Truncate(string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason);
        CompletedAt = now;
    }

    public void Cancel(DateTimeOffset now)
    {
        MoveTo(JobStatus.Canceled);
        CompletedAt = now;
    }

    public void RecordProgress(int pagesDiscovered, int pagesProcessed)
    {
        if (pagesDiscovered < 0 || pagesProcessed < 0 || pagesProcessed > pagesDiscovered)
        {
            throw new ArgumentOutOfRangeException(nameof(pagesProcessed), "Counts must satisfy 0 <= processed <= discovered.");
        }

        PagesDiscovered = pagesDiscovered;
        PagesProcessed = pagesProcessed;
    }

    private void MoveTo(JobStatus target)
    {
        if (!JobStatusRules.CanMove(Status, target))
        {
            throw new InvalidJobTransitionException(Id, Status, target);
        }

        Status = target;
    }

    private static string Truncate(string value) =>
        value.Length <= MaxFailureReasonLength ? value : value[..MaxFailureReasonLength];
}
