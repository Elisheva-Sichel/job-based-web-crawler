using System.Collections.Concurrent;
using Crawler.Domain;
using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.UnitTests.Api;

/// <summary>Runs the real API pipeline in memory with Postgres and Kafka replaced by fakes.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public InMemoryJobRepository Jobs { get; } = new();

    public FakeQueue Queue { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IJobRepository>(Jobs);
            services.AddSingleton<IPageStore>(new EmptyPageStore());
            services.AddSingleton<ICrawlJobQueue>(Queue);
        });
    }
}

public sealed class InMemoryJobRepository : IJobRepository
{
    private readonly ConcurrentDictionary<Guid, CrawlJob> _jobs = new();

    public Task AddAsync(CrawlJob job, CancellationToken ct)
    {
        _jobs[job.Id] = job;
        return Task.CompletedTask;
    }

    public Task<CrawlJob?> GetAsync(Guid jobId, CancellationToken ct) => Task.FromResult(_jobs.GetValueOrDefault(jobId));

    public Task SaveAsync(CrawlJob job, CancellationToken ct) => Task.CompletedTask;

    public Task<PagedResult<CrawlJob>> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        var ordered = _jobs.Values.OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id).ToList();
        return Task.FromResult(new PagedResult<CrawlJob>(ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), page, pageSize, ordered.Count));
    }

    public Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct) => Task.CompletedTask;
}

public sealed class FakeQueue : ICrawlJobQueue
{
    public ConcurrentQueue<(Guid JobId, string CorrelationId)> Published { get; } = new();

    public bool Fail { get; set; }

    public Task EnqueueAsync(CrawlJob job, string correlationId, CancellationToken ct)
    {
        if (Fail)
        {
            throw new InvalidOperationException("broker down");
        }

        Published.Enqueue((job.Id, correlationId));
        return Task.CompletedTask;
    }
}

internal sealed class EmptyPageStore : IPageStore
{
    public Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<CrawledPage>> GetPagesAsync(Guid jobId, CancellationToken ct) => Task.FromResult<IReadOnlyList<CrawledPage>>([]);

    public Task<PageSummary> GetSummaryAsync(Guid jobId, CancellationToken ct) => Task.FromResult(PageSummary.Empty);

    public Task<IReadOnlyList<PageEdge>> GetEdgesAsync(Guid jobId, long pageId, CancellationToken ct) => Task.FromResult<IReadOnlyList<PageEdge>>([]);
}
