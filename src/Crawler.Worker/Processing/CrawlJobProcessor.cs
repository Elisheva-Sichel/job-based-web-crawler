using Crawler.Domain;
using Crawler.Domain.Jobs;
using Crawler.Worker.Crawling;

namespace Crawler.Worker.Processing;

/// <summary>The message refers to a job that does not exist. Retrying cannot help: poison message.</summary>
public sealed class UnknownJobException(Guid jobId) : Exception($"Job {jobId} does not exist.");

/// <summary>
/// Runs one job: Pending/Running → Running → Completed | Failed (Canceled is set by the API).
/// Safe to run twice for the same job (at-least-once delivery):
///  - a job that is already terminal is skipped (duplicate delivery after completion, or canceled);
///  - a job that is Running is crawled again; page/edge upserts make the rows identical.
/// </summary>
public sealed class CrawlJobProcessor(IServiceScopeFactory scopes, TimeProvider time, ILogger<CrawlJobProcessor> logger)
{
    private const int MaxConcurrencyRetries = 3;

    public async Task ProcessAsync(Guid jobId, CancellationToken ct)
    {
        var job = await UpdateJobAsync(jobId, j => j.Start(time.GetUtcNow()), ct);
        if (job is null)
        {
            logger.LogInformation("Job is already finished; nothing to do (duplicate delivery or canceled)");
            return;
        }

        CrawlOutcome outcome;
        await using (var scope = scopes.CreateAsyncScope())
        {
            outcome = await scope.ServiceProvider.GetRequiredService<CrawlEngine>().RunAsync(job, ct);
        }

        var finished = outcome switch
        {
            CrawlOutcome.Completed => await UpdateJobAsync(jobId, j => j.Complete(time.GetUtcNow()), ct),
            CrawlOutcome.Failed failed => await UpdateJobAsync(jobId, j => j.Fail(failed.Reason, time.GetUtcNow()), ct),
            _ => null, // Canceled: the API already set the status
        };

        logger.LogInformation("Job finished with {Outcome} (status {Status})", outcome, finished?.Status.ToString() ?? "unchanged");
    }

    /// <summary>Best effort, used when a message goes to the DLQ: the job must not stay Running forever.</summary>
    public async Task TryMarkFailedAsync(Guid jobId, string reason)
    {
        try
        {
            await UpdateJobAsync(jobId, j => j.Fail(reason, time.GetUtcNow()), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not mark job {JobId} as Failed", jobId);
        }
    }

    /// <summary>
    /// Re-reads the job, applies the change and saves; retries on optimistic-concurrency conflicts
    /// (the API may cancel at the same moment). Returns null if the job is already terminal.
    /// </summary>
    private async Task<CrawlJob?> UpdateJobAsync(Guid jobId, Action<CrawlJob> change, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<IJobRepository>();

            var job = await jobs.GetAsync(jobId, ct) ?? throw new UnknownJobException(jobId);
            if (job.IsTerminal)
            {
                return null;
            }

            change(job);
            try
            {
                await jobs.SaveAsync(job, ct);
                return job;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxConcurrencyRetries)
            {
                logger.LogDebug("Concurrency conflict updating job, attempt {Attempt}", attempt);
            }
        }
    }
}
