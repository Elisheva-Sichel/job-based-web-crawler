namespace Crawler.Domain.Jobs;

public interface IJobRepository
{
    Task AddAsync(CrawlJob job, CancellationToken ct);

    /// <summary>Returns a tracked job; change it through its methods, then call <see cref="SaveAsync"/>.</summary>
    Task<CrawlJob?> GetAsync(Guid jobId, CancellationToken ct);

    /// <exception cref="ConcurrencyConflictException">The job changed since it was read (e.g. canceled by the API).</exception>
    Task SaveAsync(CrawlJob job, CancellationToken ct);

    /// <summary>History, most recent first. <paramref name="page"/> is 1-based.</summary>
    Task<PagedResult<CrawlJob>> ListAsync(int page, int pageSize, CancellationToken ct);

    /// <summary>
    /// Atomic progress update that never moves counters backwards and only touches Running jobs,
    /// so it cannot race with a status change.
    /// </summary>
    Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct);
}
