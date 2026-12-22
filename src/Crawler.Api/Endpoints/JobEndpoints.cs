using Crawler.Api.Application;
using Crawler.Api.Contracts;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Observability;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Crawler.Api.Endpoints;

public static class JobEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var jobs = app.MapGroup("/api/jobs").WithTags("Jobs");

        jobs.MapPost("/", CreateJob).WithSummary("Start a crawl job");
        jobs.MapGet("/", ListJobs).WithSummary("Job history, most recent first");
        jobs.MapGet("/{jobId:guid}", GetJob).WithName(nameof(GetJob)).WithSummary("Job status, progress and summary");
        jobs.MapGet("/{jobId:guid}/tree", GetTree).WithSummary("Discovered pages as a tree (partial while running)");
        jobs.MapGet("/{jobId:guid}/pages/{pageId:long}/links", GetPageLinks).WithSummary("Outgoing links of one page");
        jobs.MapPost("/{jobId:guid}/cancel", CancelJob).WithSummary("Cancel a pending or running job");

        return app;
    }

    private static async Task<AcceptedAtRoute<CreateJobResponse>> CreateJob(
        CreateJobRequest request, JobCommands commands, HttpContext http, CancellationToken ct)
    {
        var correlationId = http.Items[CorrelationId.LogProperty] as string ?? CorrelationId.New();
        var job = await commands.CreateAsync(request.Url, request.MaxDepth, correlationId, ct);

        // 202: the crawl happens asynchronously; Location points at the status resource to poll.
        return TypedResults.AcceptedAtRoute(new CreateJobResponse(job.Id), nameof(GetJob), new { jobId = job.Id });
    }

    private static async Task<Results<Ok<PagedResponse<JobListItemResponse>>, ValidationProblem>> ListJobs(
        IJobRepository jobs, CancellationToken ct, int page = 1, int pageSize = DefaultPageSize)
    {
        var errors = new Dictionary<string, string[]>();
        if (page < 1)
        {
            errors["page"] = ["Must be 1 or greater."];
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors["pageSize"] = [$"Must be between 1 and {MaxPageSize}."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var result = await jobs.ListAsync(page, pageSize, ct);
        return TypedResults.Ok(result.Map(j => j.ToListItem()));
    }

    private static async Task<Results<Ok<JobResponse>, NotFound>> GetJob(
        Guid jobId, IJobRepository jobs, IPageStore pages, CancellationToken ct)
    {
        var job = await jobs.GetAsync(jobId, ct);
        if (job is null)
        {
            return TypedResults.NotFound();
        }

        var summary = await pages.GetSummaryAsync(jobId, ct);
        return TypedResults.Ok(job.ToResponse(summary));
    }

    private static async Task<Results<Ok<JobTreeResponse>, NotFound>> GetTree(
        Guid jobId, IJobRepository jobs, IPageStore pages, CancellationToken ct)
    {
        var job = await jobs.GetAsync(jobId, ct);
        if (job is null)
        {
            return TypedResults.NotFound();
        }

        var allPages = await pages.GetPagesAsync(jobId, ct);
        var roots = PageTree.Build(allPages).Select(n => n.ToResponse()).ToList();
        return TypedResults.Ok(new JobTreeResponse(job.Id, job.Status, allPages.Count, roots));
    }

    private static async Task<Ok<IReadOnlyList<PageLinkResponse>>> GetPageLinks(
        Guid jobId, long pageId, IPageStore pages, CancellationToken ct)
    {
        var edges = await pages.GetEdgesAsync(jobId, pageId, ct);
        return TypedResults.Ok<IReadOnlyList<PageLinkResponse>>(edges.Select(e => new PageLinkResponse(e.ToUrl, e.IsInternal)).ToList());
    }

    private static async Task<Results<Ok<JobResponse>, NotFound>> CancelJob(
        Guid jobId, JobCommands commands, IPageStore pages, CancellationToken ct)
    {
        var job = await commands.CancelAsync(jobId, ct);
        if (job is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(job.ToResponse(await pages.GetSummaryAsync(jobId, ct)));
    }
}
