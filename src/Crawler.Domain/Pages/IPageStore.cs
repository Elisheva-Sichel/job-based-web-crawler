using Crawler.Domain.Links;

namespace Crawler.Domain.Pages;

public interface IPageStore
{
    /// <summary>
    /// Idempotent: upserts the page on (job, url) and replaces its outgoing edges, in one transaction.
    /// Saving the same page twice leaves exactly one page row and one edge row per link.
    /// On conflict the first-discovery position (depth, parent) is kept; the fetch result is refreshed.
    /// </summary>
    /// <returns>The page id (existing or new).</returns>
    Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct);

    /// <summary>All pages of a job, in discovery order.</summary>
    Task<IReadOnlyList<CrawledPage>> GetPagesAsync(Guid jobId, CancellationToken ct);

    Task<PageSummary> GetSummaryAsync(Guid jobId, CancellationToken ct);

    /// <summary>Outgoing links of one page.</summary>
    Task<IReadOnlyList<PageEdge>> GetEdgesAsync(Guid jobId, long pageId, CancellationToken ct);
}
