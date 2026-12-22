using System.Collections.Concurrent;
using Crawler.Domain;
using Crawler.Domain.Jobs;

namespace Crawler.IntegrationTests.Support;

/// <summary>
/// Jobs kept in memory. GetAsync returns the stored instance, so a change followed by SaveAsync is "persisted"
/// just like with a tracked EF entity. Optimistic concurrency is covered by the Postgres tests instead.
/// </summary>
public sealed class InMemoryJobRepository : IJobRepository
{
    private readonly ConcurrentDictionary<Guid, CrawlJob> _jobs = new();

    public CrawlJob this[Guid jobId] => _jobs[jobId];

    public Task AddAsync(CrawlJob job, CancellationToken ct)
    {
        _jobs[job.Id] = job;
        return Task.CompletedTask;
    }

    public Task<CrawlJob?> GetAsync(Guid jobId, CancellationToken ct) => Task.FromResult(_jobs.GetValueOrDefault(jobId));

    public Task SaveAsync(CrawlJob job, CancellationToken ct) => Task.CompletedTask;

    public Task<PagedResult<CrawlJob>> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        var all = _jobs.Values.OrderByDescending(j => j.CreatedAt).ToList();
        return Task.FromResult(new PagedResult<CrawlJob>(all.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, all.Count));
    }

    public Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct) => Task.CompletedTask;
}
