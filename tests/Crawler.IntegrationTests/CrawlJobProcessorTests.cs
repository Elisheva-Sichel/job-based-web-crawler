using System.Net;
using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Infrastructure.Html;
using Crawler.IntegrationTests.Support;
using Crawler.Worker;
using Crawler.Worker.Crawling;
using Crawler.Worker.Fetching;
using Crawler.Worker.Processing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.IntegrationTests;

/// <summary>
/// The job lifecycle around a crawl, as the consumer drives it for each delivered message.
/// These are the at-least-once guarantees: a duplicate or late message must never undo a finished job.
/// </summary>
public class CrawlJobProcessorTests
{
    private const string Root = "https://example.com/";

    private readonly InMemoryJobRepository _jobs = new();
    private readonly InMemoryCrawlStore _store = new();

    private CrawlJobProcessor Processor(FixtureSite site)
    {
        var options = Options.Create(new CrawlOptions { MaxConcurrency = 4, CancellationPollMilliseconds = 50 });
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddSingleton(options)
            .AddSingleton<IJobRepository>(_jobs)
            .AddSingleton<ICrawlStore>(_store)
            .AddSingleton<IHtmlLinkExtractor, HtmlLinkExtractor>()
            .AddSingleton<IPageFetcher>(sp => new PageFetcher(new HttpClient(site), options, NullLogger<PageFetcher>.Instance))
            .AddTransient<CrawlEngine>()
            .BuildServiceProvider();

        return new CrawlJobProcessor(services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<CrawlJobProcessor>.Instance);
    }

    private async Task<CrawlJob> NewJob()
    {
        var job = CrawlJob.Create(Root, maxDepth: 2, maxPages: 200, DateTimeOffset.UtcNow);
        await _jobs.AddAsync(job, CancellationToken.None);
        return job;
    }

    [Fact]
    public async Task Pending_job_is_started_crawled_and_completed()
    {
        var job = await NewJob();

        await Processor(FixtureSite.ExampleSite()).ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(JobStatus.Completed, _jobs[job.Id].Status);
        Assert.NotNull(_jobs[job.Id].StartedAt);
        Assert.NotNull(_jobs[job.Id].CompletedAt);
        Assert.Equal(5, _store.Pages.Count);
    }

    [Fact]
    public async Task Duplicate_delivery_of_a_completed_job_changes_nothing()
    {
        var job = await NewJob();
        var site = FixtureSite.ExampleSite();
        var processor = Processor(site);
        await processor.ProcessAsync(job.Id, CancellationToken.None);
        var completedAt = _jobs[job.Id].CompletedAt;
        var requests = site.RequestCount;

        await processor.ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(JobStatus.Completed, _jobs[job.Id].Status);
        Assert.Equal(completedAt, _jobs[job.Id].CompletedAt);
        Assert.Equal(requests, site.RequestCount); // nothing fetched again
    }

    [Fact]
    public async Task Redelivery_of_a_running_job_crawls_again_and_keeps_the_original_start_time()
    {
        // The worker crashed mid-crawl: the job is Running and the uncommitted message comes back.
        var job = await NewJob();
        var firstStart = DateTimeOffset.UtcNow.AddMinutes(-3);
        job.Start(firstStart);

        await Processor(FixtureSite.ExampleSite()).ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(JobStatus.Completed, _jobs[job.Id].Status);
        Assert.Equal(firstStart, _jobs[job.Id].StartedAt);
        Assert.Equal(5, _store.Pages.Count);
    }

    [Fact]
    public async Task Job_canceled_before_a_worker_picked_it_up_is_not_crawled()
    {
        var job = await NewJob();
        job.Cancel(DateTimeOffset.UtcNow);
        var site = FixtureSite.ExampleSite();

        await Processor(site).ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(JobStatus.Canceled, _jobs[job.Id].Status);
        Assert.Equal(0, site.RequestCount);
    }

    [Fact]
    public async Task Cancel_during_the_crawl_is_not_overwritten_when_the_crawl_stops()
    {
        var job = await NewJob();
        var site = FixtureSite.ExampleSite();
        site.Delay = TimeSpan.FromMilliseconds(300);

        var processing = Processor(site).ProcessAsync(job.Id, CancellationToken.None);
        await Task.Delay(100);
        _jobs[job.Id].Cancel(DateTimeOffset.UtcNow); // what the API does
        _store.Status = JobStatus.Canceled;          // what the engine's cancellation watcher reads
        await processing;

        Assert.Equal(JobStatus.Canceled, _jobs[job.Id].Status);
        Assert.True(_store.Pages.Count < 5);
    }

    [Fact]
    public async Task Start_page_404_fails_the_job_with_a_reason()
    {
        var job = await NewJob();
        var site = new FixtureSite().Status("/", HttpStatusCode.NotFound);

        await Processor(site).ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(JobStatus.Failed, _jobs[job.Id].Status);
        Assert.Contains("404", _jobs[job.Id].FailureReason);
    }

    [Fact]
    public async Task Start_page_503_throws_a_transient_error_and_leaves_the_job_running_for_the_retry()
    {
        var job = await NewJob();
        var site = new FixtureSite().Status("/", HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<TransientCrawlException>(() => Processor(site).ProcessAsync(job.Id, CancellationToken.None));

        Assert.Equal(JobStatus.Running, _jobs[job.Id].Status);
    }

    [Fact]
    public async Task Message_for_an_unknown_job_is_a_poison_message()
    {
        await Assert.ThrowsAsync<UnknownJobException>(
            () => Processor(FixtureSite.ExampleSite()).ProcessAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Job_sent_to_the_dlq_is_marked_failed_but_a_finished_job_is_left_alone()
    {
        var running = await NewJob();
        running.Start(DateTimeOffset.UtcNow);
        var completed = await NewJob();
        var processor = Processor(FixtureSite.ExampleSite());
        await processor.ProcessAsync(completed.Id, CancellationToken.None);

        await processor.TryMarkFailedAsync(running.Id, "Gave up after 3 attempt(s)");
        await processor.TryMarkFailedAsync(completed.Id, "late duplicate");

        Assert.Equal(JobStatus.Failed, _jobs[running.Id].Status);
        Assert.Equal("Gave up after 3 attempt(s)", _jobs[running.Id].FailureReason);
        Assert.Equal(JobStatus.Completed, _jobs[completed.Id].Status);
    }
}
