using System.Net;
using System.Security.Authentication;
using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Infrastructure.Html;
using Crawler.IntegrationTests.Support;
using Crawler.Worker;
using Crawler.Worker.Crawling;
using Crawler.Worker.Fetching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crawler.IntegrationTests;

/// <summary>
/// End-to-end crawl over local HTML fixtures: real PageFetcher (HTTP response handling),
/// real AngleSharp extractor, real URL normalization / ratio, real BFS engine.
/// Only the network (fixture handler) and the database (in-memory store with SQL-equivalent upserts) are replaced.
/// </summary>
public class CrawlEngineTests
{
    private const string Root = "https://example.com/";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly InMemoryCrawlStore _store = new();

    private CrawlEngine Engine(FixtureSite site, int cancellationPollMs = 2000)
    {
        var options = Options.Create(new CrawlOptions { MaxConcurrency = 4, CancellationPollMilliseconds = cancellationPollMs });
        var fetcher = new PageFetcher(new HttpClient(site), options, NullLogger<PageFetcher>.Instance);
        return new CrawlEngine(fetcher, new HtmlLinkExtractor(), _store, options, TimeProvider.System, NullLogger<CrawlEngine>.Instance);
    }

    private static CrawlJob Job(int maxDepth = 2, int maxPages = 200) => CrawlJob.Create(Root, maxDepth, maxPages, Now);

    [Fact]
    public async Task Crawls_the_design_example_with_expected_ratios_tree_and_edges()
    {
        var outcome = await Engine(FixtureSite.ExampleSite()).RunAsync(Job(), CancellationToken.None);

        Assert.Equal(new CrawlOutcome.Completed(5, PageLimitReached: false), outcome);

        // url → (depth, parent url, ratio, outgoing, internal)
        var expected = new Dictionary<string, (int Depth, string? Parent, double Ratio, int Out, int In)>
        {
            ["https://example.com/"] = (0, null, 2d / 3, 3, 2),
            ["https://example.com/about"] = (1, "https://example.com/", 0.5, 2, 1),
            ["https://example.com/blog"] = (1, "https://example.com/", 1.0, 2, 2),
            ["https://example.com/blog/post-1"] = (2, "https://example.com/blog", 0.5, 2, 1),
            ["https://example.com/blog/post-2"] = (2, "https://example.com/blog", 0.0, 0, 0),
        };

        Assert.Equal(expected.Keys.Order(), _store.Pages.Select(p => p.Page.Url).Order());
        foreach (var (url, e) in expected)
        {
            var stored = _store.Page(url);
            Assert.Equal(PageStatus.Crawled, stored.Page.Status);
            Assert.Equal(e.Depth, stored.Depth);
            Assert.Equal(e.Parent is null ? null : _store.Page(e.Parent).Id, stored.ParentPageId);
            Assert.Equal(e.Ratio, stored.Page.DomainLinkRatio!.Value, precision: 10);
            Assert.Equal(e.Out, stored.Page.OutgoingLinkCount);
            Assert.Equal(e.In, stored.Page.InternalLinkCount);
        }

        // Edges include external links and links back to already-visited pages.
        Assert.Equal(
            ["https://example.com/about", "https://example.com/blog", "https://github.com/example"],
            _store.EdgesOf(Root).Select(l => l.Url.Value).Order());
        Assert.Contains(_store.EdgesOf("https://example.com/about"), l => l.Url.Value == Root && l.IsInternal);
        Assert.Equal(9, _store.EdgeCount);

        Assert.Equal(5, _store.PagesDiscovered);
        Assert.Equal(5, _store.PagesProcessed);
    }

    [Fact]
    public async Task Start_page_redirecting_to_www_counts_the_www_host_as_internal_and_is_not_crawled_twice()
    {
        // example.com/ → www.example.com/, as many real sites do. Without special handling every link
        // on the start page would look external and the crawl would stop after one page.
        var site = new FixtureSite()
            .AlsoServe("www.example.com")
            .Redirect(Root, "https://www.example.com/")
            .Html("/", """
                <a href="/about">relative</a>
                <a href="https://www.example.com/blog">absolute www</a>
                <a href="https://www.example.com/">home, where we landed</a>
                <a href="https://example.com/contact">original host</a>
                <a href="https://github.com/example">external</a>
                """)
            .Html("/about", "<p>about</p>")
            .Html("/blog", "<p>blog</p>")
            .Html("/contact", "<p>contact</p>");

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        Assert.Equal(new CrawlOutcome.Completed(4, PageLimitReached: false), outcome);
        var root = _store.Page(Root).Page;
        Assert.Equal(4, root.InternalLinkCount);
        Assert.Equal(0.8, root.DomainLinkRatio!.Value, precision: 10);
        Assert.Equal(
            [Root, "https://example.com/contact", "https://www.example.com/about", "https://www.example.com/blog"],
            _store.Pages.Select(p => p.Page.Url).Order(StringComparer.Ordinal));
        Assert.Equal(4, site.RequestCount); // the landing address was not fetched again
    }

    [Fact]
    public async Task Start_page_redirecting_to_another_domain_does_not_widen_the_crawl()
    {
        // A start URL that redirects elsewhere (possibly to an internal host) must not make that host crawlable.
        var site = new FixtureSite()
            .AlsoServe("internal.test")
            .Redirect(Root, "https://internal.test/")
            .Html("/", """
                <a href="/admin">relative, on internal.test</a>
                <a href="https://internal.test/secrets">absolute, on internal.test</a>
                <a href="https://example.com/contact">original host</a>
                """)
            .Html("/admin", "<p>admin</p>")
            .Html("/secrets", "<p>secrets</p>")
            .Html("/contact", "<p>contact</p>");

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        Assert.Equal(new CrawlOutcome.Completed(2, PageLimitReached: false), outcome);
        Assert.Equal([Root, "https://example.com/contact"], _store.Pages.Select(p => p.Page.Url).Order(StringComparer.Ordinal));
        Assert.Equal(1, _store.Page(Root).Page.InternalLinkCount);
    }

    [Fact]
    public async Task Pages_at_max_depth_are_analyzed_but_their_links_are_not_followed()
    {
        await Engine(FixtureSite.ExampleSite()).RunAsync(Job(maxDepth: 1), CancellationToken.None);

        Assert.Equal(3, _store.Pages.Count);
        Assert.Equal(1.0, _store.Page("https://example.com/blog").Page.DomainLinkRatio);
        Assert.DoesNotContain(_store.Pages, p => p.Page.Url.Contains("post"));
    }

    [Fact]
    public async Task Depth_zero_crawls_only_the_start_page()
    {
        var site = FixtureSite.ExampleSite();

        await Engine(site).RunAsync(Job(maxDepth: 0), CancellationToken.None);

        Assert.Single(_store.Pages);
        Assert.Equal(1, site.RequestCount);
    }

    [Fact]
    public async Task Stops_discovering_at_the_page_limit()
    {
        var outcome = await Engine(FixtureSite.ExampleSite()).RunAsync(Job(maxPages: 2), CancellationToken.None);

        Assert.Equal(new CrawlOutcome.Completed(2, PageLimitReached: true), outcome);
        Assert.Equal(2, _store.Pages.Count);
    }

    [Fact]
    public async Task Each_url_is_fetched_once_per_job()
    {
        var site = FixtureSite.ExampleSite();

        await Engine(site).RunAsync(Job(), CancellationToken.None);

        // "/" is linked from /about and "/blog" from post-1 and twice from the root: still 5 requests.
        Assert.Equal(5, site.RequestCount);
    }

    [Fact]
    public async Task Running_the_same_job_twice_produces_identical_rows()
    {
        // Simulates at-least-once delivery: the same message is processed a second time.
        var job = Job();

        await Engine(FixtureSite.ExampleSite()).RunAsync(job, CancellationToken.None);
        var firstPages = _store.Pages.Select(p => (p.Id, p.Page.Url, p.ParentPageId, p.Depth)).ToList();
        var firstEdges = _store.EdgeCount;

        await Engine(FixtureSite.ExampleSite()).RunAsync(job, CancellationToken.None);

        Assert.Equal(firstPages, _store.Pages.Select(p => (p.Id, p.Page.Url, p.ParentPageId, p.Depth)).ToList());
        Assert.Equal(firstEdges, _store.EdgeCount);
    }

    [Fact]
    public async Task Non_html_and_broken_links_are_recorded_and_the_crawl_continues()
    {
        var site = FixtureSite.ExampleSite()
            .Html("/", """<a href="/about">a</a><a href="/report.pdf">pdf</a><a href="/missing">gone</a><a href="/flaky">flaky</a>""")
            .Bytes("/report.pdf", "application/pdf")
            .Status("/flaky", HttpStatusCode.ServiceUnavailable);

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        Assert.IsType<CrawlOutcome.Completed>(outcome);
        Assert.Equal(PageStatus.Crawled, _store.Page("https://example.com/about").Page.Status);

        var pdf = _store.Page("https://example.com/report.pdf").Page;
        Assert.Equal(PageStatus.SkippedNotHtml, pdf.Status);
        Assert.Null(pdf.DomainLinkRatio);

        var missing = _store.Page("https://example.com/missing").Page;
        Assert.Equal(PageStatus.Failed, missing.Status);
        Assert.Equal(404, missing.HttpStatusCode);

        Assert.Equal(503, _store.Page("https://example.com/flaky").Page.HttpStatusCode);
    }

    [Fact]
    public async Task Start_page_4xx_fails_the_job_permanently()
    {
        var site = new FixtureSite().Status("/", HttpStatusCode.NotFound);

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        var failed = Assert.IsType<CrawlOutcome.Failed>(outcome);
        Assert.Contains("HTTP 404", failed.Reason);
        Assert.Equal(PageStatus.Failed, Assert.Single(_store.Pages).Page.Status);
    }

    [Fact]
    public async Task Start_page_5xx_is_transient_so_the_message_will_be_retried()
    {
        var site = new FixtureSite().Status("/", HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<TransientCrawlException>(() => Engine(site).RunAsync(Job(), CancellationToken.None));
        Assert.Empty(_store.Pages);
    }

    private static HttpRequestException TlsFailure() =>
        new("The SSL connection could not be established, see inner exception.",
            new AuthenticationException("The remote certificate is invalid because of errors in the certificate chain: PartialChain"));

    [Fact]
    public async Task Start_page_tls_failure_fails_the_job_immediately_without_retry()
    {
        var site = new FixtureSite().Throw("/", TlsFailure());

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        var failed = Assert.IsType<CrawlOutcome.Failed>(outcome); // not TransientCrawlException → no retry topic
        Assert.Contains("TLS certificate not trusted", failed.Reason);
        Assert.Contains("PartialChain", failed.Reason);
        Assert.Equal(PageStatus.Failed, Assert.Single(_store.Pages).Page.Status);
    }

    [Fact]
    public async Task Child_page_tls_failure_is_recorded_and_the_crawl_continues()
    {
        var site = FixtureSite.ExampleSite().Throw("/about", TlsFailure());

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        Assert.IsType<CrawlOutcome.Completed>(outcome);
        var about = _store.Page("https://example.com/about").Page;
        Assert.Equal(PageStatus.Failed, about.Status);
        Assert.StartsWith("TLS certificate not trusted", about.Error);
        Assert.Equal(PageStatus.Crawled, _store.Page("https://example.com/blog/post-1").Page.Status);
    }

    [Fact]
    public async Task Start_page_that_is_not_html_completes_with_one_skipped_page()
    {
        var site = new FixtureSite().Bytes("/", "application/pdf");

        var outcome = await Engine(site).RunAsync(Job(), CancellationToken.None);

        Assert.IsType<CrawlOutcome.Completed>(outcome);
        Assert.Equal(PageStatus.SkippedNotHtml, Assert.Single(_store.Pages).Page.Status);
    }

    [Fact]
    public async Task Cancel_from_the_api_stops_the_crawl()
    {
        var site = FixtureSite.ExampleSite();
        site.Delay = TimeSpan.FromMilliseconds(300);
        _store.Status = JobStatus.Canceled; // as if the API canceled right after the crawl started

        var outcome = await Engine(site, cancellationPollMs: 50).RunAsync(Job(), CancellationToken.None);

        Assert.IsType<CrawlOutcome.Canceled>(outcome);
        Assert.True(_store.Pages.Count < 5);
    }
}
