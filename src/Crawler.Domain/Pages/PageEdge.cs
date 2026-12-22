namespace Crawler.Domain.Pages;

/// <summary>
/// A link from a crawled page to a URL (parent → child). Every distinct outgoing http(s) link is an edge,
/// including links to other hosts and to pages already visited. Unique per (JobId, FromPageId, ToUrl).
/// </summary>
public sealed class PageEdge
{
    private PageEdge()
    {
        // For EF Core.
    }

    public PageEdge(Guid jobId, long fromPageId, string toUrl, bool isInternal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toUrl);
        JobId = jobId;
        FromPageId = fromPageId;
        ToUrl = toUrl;
        IsInternal = isInternal;
    }

    public Guid JobId { get; private set; }

    public long FromPageId { get; private set; }

    public string ToUrl { get; private set; } = string.Empty;

    public bool IsInternal { get; private set; }
}
