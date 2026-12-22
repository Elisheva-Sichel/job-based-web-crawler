using Crawler.Domain;
using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Domain.Urls;

namespace Crawler.IntegrationTests.Persistence;

/// <summary>The SQL behind idempotency, progress and concurrency, against real Postgres.</summary>
[Collection(PostgresCollection.Name)]
public class PostgresStoreTests(PostgresFixture db)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    private async Task<CrawlJob> NewRunningJobAsync(DateTimeOffset? createdAt = null)
    {
        var jobs = db.Get<IJobRepository>(out var scope);
        await using var _ = scope;
        var job = CrawlJob.Create("https://example.com/", 2, 200, createdAt ?? Now);
        await jobs.AddAsync(job, default);
        job.Start(Now);
        await jobs.SaveAsync(job, default);
        return job;
    }

    private async Task<long> SaveAsync(CrawledPage page, PageLinks links)
    {
        var pages = db.Get<IPageStore>(out var scope);
        await using var _ = scope;
        return await pages.SavePageAsync(page, links.Links, default);
    }

    private static NormalizedUrl Url(string url) => UrlNormalizer.Normalize(url)!;

    [Fact]
    public async Task Saving_the_same_page_twice_keeps_one_row_and_one_edge_per_link()
    {
        var job = await NewRunningJobAsync();
        var links = PageLinks.Analyze(["/a", "/b", "https://other.com/"], new Uri("https://example.com/"), job.StartingHost);
        var page = CrawledPage.Crawled(job.Id, Url("https://example.com/"), 0, null, 200, links, Now);

        var firstId = await SaveAsync(page, links);
        var secondId = await SaveAsync(page, links); // redelivered message

        Assert.Equal(firstId, secondId);
        var store = db.Get<IPageStore>(out var scope);
        await using var _ = scope;
        Assert.Single(await store.GetPagesAsync(job.Id, default));
        var edges = await store.GetEdgesAsync(job.Id, firstId, default);
        Assert.Equal(3, edges.Count);
        Assert.Equal(2, edges.Count(e => e.IsInternal));
    }

    [Fact]
    public async Task Re_saving_refreshes_the_result_and_replaces_edges_but_keeps_tree_position()
    {
        var job = await NewRunningJobAsync();
        var rootId = await SaveAsync(CrawledPage.Crawled(job.Id, Url("https://example.com/"), 0, null, 200, PageLinks.Empty, Now), PageLinks.Empty);
        var oldLinks = PageLinks.Analyze(["/x", "/y"], new Uri("https://example.com/p"), job.StartingHost);
        var childId = await SaveAsync(CrawledPage.Crawled(job.Id, Url("https://example.com/p"), 1, rootId, 200, oldLinks, Now), oldLinks);

        // Same URL saved again from a different position, with different content.
        var newLinks = PageLinks.Analyze(["https://other.com/"], new Uri("https://example.com/p"), job.StartingHost);
        var againId = await SaveAsync(CrawledPage.Crawled(job.Id, Url("https://example.com/p"), 2, null, 200, newLinks, Now), newLinks);

        var store = db.Get<IPageStore>(out var scope);
        await using var _ = scope;
        var saved = (await store.GetPagesAsync(job.Id, default)).Single(p => p.Id == childId);
        Assert.Equal(childId, againId);
        Assert.Equal((1, rootId), (saved.Depth, saved.ParentPageId)); // first discovery wins
        Assert.Equal(0d, saved.DomainLinkRatio);                       // result refreshed
        Assert.Equal(["https://other.com/"], (await store.GetEdgesAsync(job.Id, childId, default)).Select(e => e.ToUrl));
    }

    [Fact]
    public async Task Same_url_in_two_jobs_is_two_independent_rows()
    {
        var jobA = await NewRunningJobAsync();
        var jobB = await NewRunningJobAsync();

        var idA = await SaveAsync(CrawledPage.Crawled(jobA.Id, Url("https://example.com/"), 0, null, 200, PageLinks.Empty, Now), PageLinks.Empty);
        var idB = await SaveAsync(CrawledPage.Crawled(jobB.Id, Url("https://example.com/"), 0, null, 200, PageLinks.Empty, Now), PageLinks.Empty);

        Assert.NotEqual(idA, idB);
    }

    [Fact]
    public async Task Summary_counts_pages_by_status()
    {
        var job = await NewRunningJobAsync();
        var links = PageLinks.Analyze(["/a", "https://other.com/"], new Uri("https://example.com/"), job.StartingHost);
        await SaveAsync(CrawledPage.Crawled(job.Id, Url("https://example.com/"), 0, null, 200, links, Now), links);
        await SaveAsync(CrawledPage.NotHtml(job.Id, Url("https://example.com/f.pdf"), 1, null, 200, "application/pdf", Now), PageLinks.Empty);
        await SaveAsync(CrawledPage.Failed(job.Id, Url("https://example.com/gone"), 1, null, 404, "HTTP 404", Now), PageLinks.Empty);

        var store = db.Get<IPageStore>(out var scope);
        await using var _ = scope;
        var summary = await store.GetSummaryAsync(job.Id, default);

        Assert.Equal(new PageSummary(3, 1, 1, 1, 0.5), summary);
    }

    [Fact]
    public async Task Progress_never_goes_backwards_and_ignores_finished_jobs()
    {
        var job = await NewRunningJobAsync();
        var jobs = db.Get<IJobRepository>(out var scope);
        await using var _ = scope;

        await jobs.UpdateProgressAsync(job.Id, 10, 6, default);
        await jobs.UpdateProgressAsync(job.Id, 8, 4, default); // late update from a slower task
        var running = await jobs.GetAsync(job.Id, default);
        Assert.Equal((10, 6), (running!.PagesDiscovered, running.PagesProcessed));

        running.Cancel(Now);
        await jobs.SaveAsync(running, default);
        await jobs.UpdateProgressAsync(job.Id, 50, 50, default);

        var reloaded = db.Get<IJobRepository>(out var scope2);
        await using var __ = scope2;
        Assert.Equal(6, (await reloaded.GetAsync(job.Id, default))!.PagesProcessed);
    }

    [Fact]
    public async Task Stale_status_change_is_rejected_by_optimistic_concurrency()
    {
        var job = await NewRunningJobAsync();

        // Worker and API both read the job...
        var workerRepo = db.Get<IJobRepository>(out var workerScope);
        var apiRepo = db.Get<IJobRepository>(out var apiScope);
        await using var _ = workerScope;
        await using var __ = apiScope;
        var workerCopy = (await workerRepo.GetAsync(job.Id, default))!;
        var apiCopy = (await apiRepo.GetAsync(job.Id, default))!;

        // ...the API cancels first, then the worker tries to complete its stale copy.
        apiCopy.Cancel(Now);
        await apiRepo.SaveAsync(apiCopy, default);
        workerCopy.Complete(Now);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => workerRepo.SaveAsync(workerCopy, default));
    }

    [Fact]
    public async Task History_is_newest_first()
    {
        var older = await NewRunningJobAsync(Now.AddYears(5));
        var newer = await NewRunningJobAsync(Now.AddYears(6));

        var jobs = db.Get<IJobRepository>(out var scope);
        await using var _ = scope;
        var page = await jobs.ListAsync(1, 2, default);

        Assert.Equal([newer.Id, older.Id], page.Items.Select(j => j.Id));
    }
}
