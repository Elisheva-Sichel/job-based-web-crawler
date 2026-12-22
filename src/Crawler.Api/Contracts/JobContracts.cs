using Crawler.Domain;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;

namespace Crawler.Api.Contracts;

// HTTP contracts are separate from domain entities so the API shape can evolve independently of the schema.

public sealed record CreateJobRequest(string? Url, int? MaxDepth);

public sealed record CreateJobResponse(Guid JobId);

public sealed record JobProgressResponse(int PagesDiscovered, int PagesProcessed, int Percent);

public sealed record PageSummaryResponse(int TotalPages, int Crawled, int SkippedNotHtml, int Failed, double? AverageDomainLinkRatio);

public sealed record JobResponse(
    Guid JobId,
    string Url,
    JobStatus Status,
    int MaxDepth,
    int MaxPages,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    JobProgressResponse Progress,
    PageSummaryResponse Summary);

public sealed record JobListItemResponse(
    Guid JobId,
    string Url,
    JobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    int PagesProcessed);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages);

public sealed record PageNodeResponse(
    long PageId,
    string Url,
    int Depth,
    PageStatus Status,
    int? HttpStatusCode,
    double? DomainLinkRatio,
    int OutgoingLinkCount,
    int InternalLinkCount,
    string? Error,
    IReadOnlyList<PageNodeResponse> Children);

public sealed record JobTreeResponse(Guid JobId, JobStatus Status, int PageCount, IReadOnlyList<PageNodeResponse> Roots);

public sealed record PageLinkResponse(string Url, bool IsInternal);

internal static class ContractMapping
{
    public static JobResponse ToResponse(this CrawlJob job, PageSummary summary) => new(
        job.Id,
        job.Url,
        job.Status,
        job.MaxDepth,
        job.MaxPages,
        job.CreatedAt,
        job.StartedAt,
        job.CompletedAt,
        job.FailureReason,
        new JobProgressResponse(job.PagesDiscovered, job.PagesProcessed, ProgressPercent(job)),
        new PageSummaryResponse(summary.TotalPages, summary.Crawled, summary.SkippedNotHtml, summary.Failed, summary.AverageDomainLinkRatio));

    public static JobListItemResponse ToListItem(this CrawlJob job) =>
        new(job.Id, job.Url, job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt, job.PagesProcessed);

    public static PagedResponse<TOut> Map<TIn, TOut>(this PagedResult<TIn> page, Func<TIn, TOut> map) =>
        new(page.Items.Select(map).ToList(), page.Page, page.PageSize, page.TotalCount, page.TotalPages);

    public static PageNodeResponse ToResponse(this PageTreeNode node) => new(
        node.Page.Id,
        node.Page.Url,
        node.Page.Depth,
        node.Page.Status,
        node.Page.HttpStatusCode,
        node.Page.DomainLinkRatio,
        node.Page.OutgoingLinkCount,
        node.Page.InternalLinkCount,
        node.Page.Error,
        node.Children.Select(ToResponse).ToList());

    /// <summary>
    /// The total is not known up front (links are discovered while crawling), so this is processed / discovered so far,
    /// and a completed job is always 100.
    /// </summary>
    internal static int ProgressPercent(CrawlJob job) => job.Status switch
    {
        JobStatus.Completed => 100,
        _ when job.PagesDiscovered == 0 => 0,
        _ => Math.Min(99, job.PagesProcessed * 100 / job.PagesDiscovered),
    };
}
