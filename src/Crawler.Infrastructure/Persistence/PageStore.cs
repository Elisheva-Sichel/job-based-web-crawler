using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

internal sealed class PageStore(CrawlerDbContext db) : IPageStore
{
    public Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct)
    {
        // With a retrying execution strategy, a user transaction must run inside the strategy
        // so the whole unit (page + edges) is retried together.
        var strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            var pageId = await UpsertPageAsync(page, ct);
            await ReplaceEdgesAsync(page.JobId, pageId, links, ct);

            await transaction.CommitAsync(ct);
            return pageId;
        });
    }

    public async Task<IReadOnlyList<CrawledPage>> GetPagesAsync(Guid jobId, CancellationToken ct) =>
        await db.Pages.AsNoTracking()
            .Where(p => p.JobId == jobId)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);

    public async Task<PageSummary> GetSummaryAsync(Guid jobId, CancellationToken ct)
    {
        // One grouped query over the (job_id, url) index range.
        var rows = await db.Pages.AsNoTracking()
            .Where(p => p.JobId == jobId)
            .GroupBy(p => p.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), AverageRatio = g.Average(p => p.DomainLinkRatio) })
            .ToListAsync(ct);

        int CountOf(PageStatus status) => rows.FirstOrDefault(r => r.Status == status)?.Count ?? 0;

        return new PageSummary(
            TotalPages: rows.Sum(r => r.Count),
            Crawled: CountOf(PageStatus.Crawled),
            SkippedNotHtml: CountOf(PageStatus.SkippedNotHtml),
            Failed: CountOf(PageStatus.Failed),
            AverageDomainLinkRatio: rows.FirstOrDefault(r => r.Status == PageStatus.Crawled)?.AverageRatio);
    }

    public async Task<IReadOnlyList<PageEdge>> GetEdgesAsync(Guid jobId, long pageId, CancellationToken ct) =>
        await db.Edges.AsNoTracking()
            .Where(e => e.JobId == jobId && e.FromPageId == pageId)
            .OrderByDescending(e => e.IsInternal)
            .ThenBy(e => e.ToUrl)
            .ToListAsync(ct);

    private async Task<long> UpsertPageAsync(CrawledPage page, CancellationToken ct)
    {
        // ON CONFLICT keeps depth/parent (position in the tree is decided by first discovery)
        // and refreshes the fetch result. RETURNING gives the id for both insert and update.
        var ids = await db.Database.SqlQuery<long>($"""
            INSERT INTO pages (job_id, url, depth, parent_page_id, status, http_status_code,
                               outgoing_link_count, internal_link_count, domain_link_ratio, error, crawled_at)
            VALUES ({page.JobId}, {page.Url}, {page.Depth}, {page.ParentPageId}, {page.Status.ToString()}, {page.HttpStatusCode},
                    {page.OutgoingLinkCount}, {page.InternalLinkCount}, {page.DomainLinkRatio}, {page.Error}, {page.CrawledAt})
            ON CONFLICT (job_id, url) DO UPDATE SET
                status              = EXCLUDED.status,
                http_status_code    = EXCLUDED.http_status_code,
                outgoing_link_count = EXCLUDED.outgoing_link_count,
                internal_link_count = EXCLUDED.internal_link_count,
                domain_link_ratio   = EXCLUDED.domain_link_ratio,
                error               = EXCLUDED.error,
                crawled_at          = EXCLUDED.crawled_at
            RETURNING id AS "Value"
            """).ToListAsync(ct); // not composed (no First/Single), so EF sends the statement as-is

        return ids.Single();
    }

    private async Task ReplaceEdgesAsync(Guid jobId, long pageId, IReadOnlyList<OutgoingLink> links, CancellationToken ct)
    {
        // Replace rather than merge: after a re-crawl the stored edges match the page's current links exactly.
        await db.Database.ExecuteSqlAsync(
            $"DELETE FROM page_edges WHERE job_id = {jobId} AND from_page_id = {pageId}", ct);

        if (links.Count == 0)
        {
            return;
        }

        // One round trip for all links: unnest two parallel arrays into rows.
        var urls = links.Select(l => l.Url.Value).ToArray();
        var internalFlags = links.Select(l => l.IsInternal).ToArray();

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO page_edges (job_id, from_page_id, to_url, is_internal)
            SELECT {jobId}, {pageId}, link.url, link.is_internal
            FROM unnest({urls}::text[], {internalFlags}::boolean[]) AS link(url, is_internal)
            ON CONFLICT DO NOTHING
            """, ct);
    }
}
