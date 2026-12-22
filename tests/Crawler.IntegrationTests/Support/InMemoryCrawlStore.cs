using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Worker.Crawling;

namespace Crawler.IntegrationTests.Support;

/// <summary>
/// Thread-safe store with the same semantics as the SQL implementation:
/// upsert on (job, url) keeping the first depth/parent, edges replaced per page, progress never decreases.
/// </summary>
public sealed class InMemoryCrawlStore : ICrawlStore
{
    private readonly object _lock = new();
    private readonly Dictionary<string, StoredPage> _pagesByUrl = new();
    private readonly Dictionary<long, List<OutgoingLink>> _edges = new();
    private long _nextId;

    public sealed record StoredPage(long Id, CrawledPage Page, long? ParentPageId, int Depth);

    public JobStatus Status { get; set; } = JobStatus.Running;

    public int PagesDiscovered { get; private set; }

    public int PagesProcessed { get; private set; }

    public IReadOnlyList<StoredPage> Pages
    {
        get { lock (_lock) { return _pagesByUrl.Values.OrderBy(p => p.Id).ToList(); } }
    }

    public StoredPage Page(string url) => Pages.Single(p => p.Page.Url == url);

    public IReadOnlyList<OutgoingLink> EdgesOf(string url)
    {
        lock (_lock)
        {
            return _edges.GetValueOrDefault(_pagesByUrl[url].Id) ?? [];
        }
    }

    public int EdgeCount
    {
        get { lock (_lock) { return _edges.Values.Sum(e => e.Count); } }
    }

    public Task<long> SavePageAsync(CrawledPage page, IReadOnlyList<OutgoingLink> links, CancellationToken ct)
    {
        lock (_lock)
        {
            var stored = _pagesByUrl.TryGetValue(page.Url, out var existing)
                ? existing with { Page = page } // keep first id, depth and parent
                : new StoredPage(++_nextId, page, page.ParentPageId, page.Depth);
            _pagesByUrl[page.Url] = stored;
            _edges[stored.Id] = links.DistinctBy(l => l.Url.Value).ToList();
            return Task.FromResult(stored.Id);
        }
    }

    public Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct)
    {
        lock (_lock)
        {
            PagesDiscovered = Math.Max(PagesDiscovered, pagesDiscovered);
            PagesProcessed = Math.Max(PagesProcessed, Math.Min(pagesProcessed, pagesDiscovered));
        }

        return Task.CompletedTask;
    }

    public Task<JobStatus?> GetStatusAsync(Guid jobId, CancellationToken ct) => Task.FromResult<JobStatus?>(Status);
}
