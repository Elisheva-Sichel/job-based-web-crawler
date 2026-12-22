using Crawler.Domain;
using Crawler.Domain.Jobs;
using Microsoft.Extensions.Options;

namespace Crawler.Api.Application;

public sealed class CrawlLimitsOptions
{
    public const string SectionName = "Crawl";

    public int MaxPagesPerJob { get; set; } = CrawlJob.DefaultMaxPages;
}

/// <summary>The broker did not accept the job. Mapped to 503; the job is marked Failed so it never hangs in Pending.</summary>
public sealed class JobEnqueueFailedException(Guid jobId, Exception inner)
    : Exception($"Job {jobId} was saved but could not be queued.", inner)
{
    public Guid JobId { get; } = jobId;
}

/// <summary>Write use-cases of the API. Reads go straight to the repositories from the endpoints.</summary>
public sealed class JobCommands(
    IJobRepository jobs,
    ICrawlJobQueue queue,
    IOptions<CrawlLimitsOptions> limits,
    TimeProvider time,
    ILogger<JobCommands> logger)
{
    private const int MaxConcurrencyRetries = 3;

    /// <summary>
    /// Save first, then publish. If publishing fails the job is marked Failed (compensation).
    /// A crash between the two steps would leave a Pending job without a message — the outbox pattern
    /// would close that gap; see README "Known limitations".
    /// </summary>
    public async Task<CrawlJob> CreateAsync(string? url, int? maxDepth, string correlationId, CancellationToken ct)
    {
        var job = CrawlJob.Create(url ?? string.Empty, maxDepth, limits.Value.MaxPagesPerJob, time.GetUtcNow());
        await jobs.AddAsync(job, ct);

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["JobId"] = job.Id });
        try
        {
            await queue.EnqueueAsync(job, correlationId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not publish job {JobId}; marking it Failed", job.Id);
            job.Fail("Could not queue the job: message broker unavailable.", time.GetUtcNow());
            await jobs.SaveAsync(job, CancellationToken.None);
            throw new JobEnqueueFailedException(job.Id, ex);
        }

        logger.LogInformation("Job {JobId} created for {Url} with maxDepth {MaxDepth}", job.Id, job.Url, job.MaxDepth);
        return job;
    }

    /// <returns>The canceled job, or null if it does not exist.</returns>
    /// <exception cref="InvalidJobTransitionException">The job already finished.</exception>
    public async Task<CrawlJob?> CancelAsync(Guid jobId, CancellationToken ct)
    {
        // The worker updates the same row; on a concurrency conflict re-read and decide again.
        for (var attempt = 1; ; attempt++)
        {
            var job = await jobs.GetAsync(jobId, ct);
            if (job is null)
            {
                return null;
            }

            job.Cancel(time.GetUtcNow());
            try
            {
                await jobs.SaveAsync(job, ct);
                logger.LogInformation("Job {JobId} canceled", jobId);
                return job;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxConcurrencyRetries)
            {
                logger.LogDebug("Concurrency conflict canceling job {JobId}, attempt {Attempt}", jobId, attempt);
            }
        }
    }
}
