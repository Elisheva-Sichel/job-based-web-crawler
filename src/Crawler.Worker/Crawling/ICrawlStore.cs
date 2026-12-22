using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;

namespace Crawler.Worker.Crawling;

/// <summary>
/// What the crawl engine needs from storage. Must be safe to call from parallel page tasks
/// (the production implementation opens a DI scope — and so a DbContext — per call).
/// </summary>
public interface ICrawlStore
{
    Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct);

    Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct);

    Task<JobStatus?> GetStatusAsync(Guid jobId, CancellationToken ct);
}

internal sealed class ScopedCrawlStore(IServiceScopeFactory scopes) : ICrawlStore
{
    public async Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPageStore>().SavePageAsync(page, links, ct);
    }

    public async Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IJobRepository>().UpdateProgressAsync(jobId, pagesDiscovered, pagesProcessed, ct);
    }

    public async Task<JobStatus?> GetStatusAsync(Guid jobId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var job = await scope.ServiceProvider.GetRequiredService<IJobRepository>().GetAsync(jobId, ct);
        return job?.Status;
    }
}
