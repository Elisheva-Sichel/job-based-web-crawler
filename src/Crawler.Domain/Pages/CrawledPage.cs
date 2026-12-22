using Crawler.Domain.Links;
using Crawler.Domain.Urls;

namespace Crawler.Domain.Pages;

public enum PageStatus
{
    /// <summary>Fetched, HTML, links analyzed.</summary>
    Crawled = 0,

    /// <summary>Fetched but not HTML (by Content-Type); no links, no ratio.</summary>
    SkippedNotHtml = 1,

    /// <summary>Could not be fetched (4xx/5xx after retries, timeout, network error).</summary>
    Failed = 2,
}

/// <summary>
/// One URL visited within a job. Unique per (JobId, Url).
/// <see cref="ParentPageId"/> is the page where the URL was first discovered; it forms the result tree.
/// </summary>
public sealed class CrawledPage
{
    public const int MaxErrorLength = 1000;

    private CrawledPage()
    {
        // For EF Core.
    }

    public long Id { get; private set; }

    public Guid JobId { get; private set; }

    public string Url { get; private set; } = string.Empty;

    public int Depth { get; private set; }

    public long? ParentPageId { get; private set; }

    public PageStatus Status { get; private set; }

    public int? HttpStatusCode { get; private set; }

    public int OutgoingLinkCount { get; private set; }

    public int InternalLinkCount { get; private set; }

    /// <summary>Null unless <see cref="Status"/> is Crawled.</summary>
    public double? DomainLinkRatio { get; private set; }

    public string? Error { get; private set; }

    public DateTimeOffset CrawledAt { get; private set; }

    public static CrawledPage Crawled(Guid jobId, NormalizedUrl url, int depth, long? parentPageId, int httpStatusCode, PageLinks links, DateTimeOffset now)
    {
        var page = New(jobId, url, depth, parentPageId, PageStatus.Crawled, now);
        page.HttpStatusCode = httpStatusCode;
        page.OutgoingLinkCount = links.TotalCount;
        page.InternalLinkCount = links.InternalCount;
        page.DomainLinkRatio = links.DomainLinkRatio;
        return page;
    }

    public static CrawledPage NotHtml(Guid jobId, NormalizedUrl url, int depth, long? parentPageId, int httpStatusCode, string? contentType, DateTimeOffset now)
    {
        var page = New(jobId, url, depth, parentPageId, PageStatus.SkippedNotHtml, now);
        page.HttpStatusCode = httpStatusCode;
        page.Error = $"Not HTML (Content-Type: {contentType ?? "none"})";
        return page;
    }

    public static CrawledPage Failed(Guid jobId, NormalizedUrl url, int depth, long? parentPageId, int? httpStatusCode, string error, DateTimeOffset now)
    {
        var page = New(jobId, url, depth, parentPageId, PageStatus.Failed, now);
        page.HttpStatusCode = httpStatusCode;
        page.Error = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
        return page;
    }

    private static CrawledPage New(Guid jobId, NormalizedUrl url, int depth, long? parentPageId, PageStatus status, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(depth);
        return new CrawledPage
        {
            JobId = jobId,
            Url = url.Value,
            Depth = depth,
            ParentPageId = parentPageId,
            Status = status,
            CrawledAt = now,
        };
    }
}
