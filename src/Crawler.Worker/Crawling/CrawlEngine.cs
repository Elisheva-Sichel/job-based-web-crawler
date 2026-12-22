using Crawler.Domain.Jobs;
using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Domain.Urls;
using Crawler.Worker.Fetching;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Crawling;

/// <summary>
/// Breadth-first crawl of one job, one depth level at a time.
///  - Pages within a level are fetched in parallel (MaxConcurrency) and saved as soon as they finish,
///    so progress and partial results are visible immediately.
///  - Children are claimed between levels, in frontier order. That makes the result deterministic
///    (same parent, same page set under the MaxPages limit) no matter which fetch finished first,
///    which is what lets a redelivered job reproduce the same rows.
///  - Only links on the starting host are followed; every link is still stored as an edge.
///  - If the start page redirects between example.com and www.example.com, the other one also counts as
///    internal, and the address it landed on counts as the start page, so it is not crawled again.
///    A redirect to any other host does not widen the crawl.
/// Transient by DI lifetime: one instance per job.
/// </summary>
public sealed class CrawlEngine(
    IPageFetcher fetcher,
    IHtmlLinkExtractor extractor,
    ICrawlStore store,
    IOptions<CrawlOptions> options,
    TimeProvider time,
    ILogger<CrawlEngine> logger)
{
    private readonly CrawlOptions _options = options.Value;
    private volatile bool _canceledByUser;

    // Written only while the start page is processed (alone, at depth 0); read-only afterwards.
    private readonly HashSet<string> _internalHosts = new(StringComparer.OrdinalIgnoreCase);

    private sealed record FrontierItem(NormalizedUrl Url, int Depth, long? ParentPageId);

    private sealed record PageResult(FrontierItem Item, long PageId, PageLinks Links, NormalizedUrl? LandedOn, string? RootFailure);

    public async Task<CrawlOutcome> RunAsync(CrawlJob job, CancellationToken ct)
    {
        using var jobCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        jobCts.CancelAfter(TimeSpan.FromMinutes(_options.MaxJobDurationMinutes));
        var watcher = WatchForCancellationAsync(job.Id, jobCts);

        try
        {
            return await CrawlAsync(job, jobCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (_canceledByUser)
            {
                logger.LogInformation("Crawl stopped: job was canceled");
                return new CrawlOutcome.Canceled();
            }

            return new CrawlOutcome.Failed($"Crawl exceeded the {_options.MaxJobDurationMinutes} minute limit.");
        }
        finally
        {
            await jobCts.CancelAsync(); // stops the watcher
            await watcher;
        }
    }

    private async Task<CrawlOutcome> CrawlAsync(CrawlJob job, CancellationToken ct)
    {
        var root = UrlNormalizer.Normalize(job.Url)
            ?? throw new InvalidOperationException($"Stored job URL '{job.Url}' is not a valid http(s) URL.");

        _internalHosts.Add(job.StartingHost);
        var claimed = new HashSet<string> { root.Value };
        var aliases = new HashSet<string>(); // other addresses of a claimed page (where the start page redirected to)
        var level = new List<FrontierItem> { new(root, 0, null) };
        var processed = 0;
        var limitReached = false;

        await store.UpdateProgressAsync(job.Id, claimed.Count, 0, ct);

        while (level.Count > 0)
        {
            var depth = level[0].Depth;
            var discovered = claimed.Count; // claims only change between levels, so this is stable here
            var results = new PageResult[level.Count];

            logger.LogInformation("Crawling depth {Depth}: {Count} page(s)", depth, level.Count);

            await Parallel.ForEachAsync(
                Enumerable.Range(0, level.Count),
                new ParallelOptions { MaxDegreeOfParallelism = _options.MaxConcurrency, CancellationToken = ct },
                async (index, token) =>
                {
                    results[index] = await CrawlPageAsync(job, level[index], token);
                    var done = Interlocked.Increment(ref processed);
                    await store.UpdateProgressAsync(job.Id, discovered, done, token);
                });

            if (results[0].RootFailure is { } rootFailure)
            {
                return new CrawlOutcome.Failed(rootFailure);
            }

            if (depth == 0 && results[0].LandedOn is { } landedOn && landedOn.Value != root.Value)
            {
                aliases.Add(landedOn.Value);
            }

            level = ClaimNextLevel(job, results, claimed, aliases, ref limitReached);
            await store.UpdateProgressAsync(job.Id, claimed.Count, processed, ct);
        }

        if (limitReached)
        {
            logger.LogInformation("Stopped discovering pages at the limit of {MaxPages}", job.MaxPages);
        }

        logger.LogInformation("Crawl finished: {Processed} page(s)", processed);
        return new CrawlOutcome.Completed(processed, limitReached);
    }

    private static List<FrontierItem> ClaimNextLevel(
        CrawlJob job, PageResult[] results, HashSet<string> claimed, HashSet<string> aliases, ref bool limitReached)
    {
        var next = new List<FrontierItem>();
        foreach (var result in results)
        {
            if (result.Item.Depth >= job.MaxDepth)
            {
                continue;
            }

            foreach (var url in result.Links.InternalUrls)
            {
                if (claimed.Contains(url.Value) || aliases.Contains(url.Value))
                {
                    continue; // already visited or queued in this job: edge stored, page not crawled again
                }

                if (claimed.Count >= job.MaxPages)
                {
                    limitReached = true;
                    return next;
                }

                claimed.Add(url.Value);
                next.Add(new FrontierItem(url, result.Item.Depth + 1, result.PageId));
            }
        }

        return next;
    }

    private async Task<PageResult> CrawlPageAsync(CrawlJob job, FrontierItem item, CancellationToken ct)
    {
        var fetch = await fetcher.FetchAsync(item.Url.ToUri(), ct);
        var isRoot = item.ParentPageId is null;

        if (isRoot && fetch.IsTransientFailure)
        {
            // Nothing useful can be crawled without the root; let the message be retried later.
            throw new TransientCrawlException($"Start page {item.Url} is unavailable: {fetch.Error}");
        }

        var now = time.GetUtcNow();
        var links = PageLinks.Empty;
        var landedOn = fetch.FinalUrl is { } finalUrl ? UrlNormalizer.Normalize(finalUrl.AbsoluteUri) : null;
        CrawledPage page;

        if (isRoot && fetch.IsSuccess && landedOn is not null && IsWwwVariant(landedOn.Host, job.StartingHost))
        {
            // example.com ↔ www.example.com is the same site. A redirect anywhere else does not widen the crawl:
            // otherwise any URL that redirects could point the crawler at another (possibly internal) host.
            _internalHosts.Add(landedOn.Host);
        }

        switch (fetch.Outcome)
        {
            case FetchOutcome.Html:
                var extracted = extractor.Extract(fetch.Html!, fetch.FinalUrl ?? item.Url.ToUri());
                links = PageLinks.Analyze(extracted.Hrefs, extracted.BaseUrl, _internalHosts);
                page = CrawledPage.Crawled(job.Id, item.Url, item.Depth, item.ParentPageId, fetch.StatusCode!.Value, links, now);
                break;
            case FetchOutcome.NotHtml:
                page = CrawledPage.NotHtml(job.Id, item.Url, item.Depth, item.ParentPageId, fetch.StatusCode!.Value, fetch.ContentType, now);
                break;
            default:
                page = CrawledPage.Failed(job.Id, item.Url, item.Depth, item.ParentPageId, fetch.StatusCode, fetch.Error ?? "Unknown error", now);
                break;
        }

        var pageId = await store.SavePageAsync(page, links.Links, ct);

        logger.LogDebug("Page {Url} at depth {Depth}: {Status}, {Links} link(s), ratio {Ratio}",
            item.Url, item.Depth, page.Status, links.TotalCount, page.DomainLinkRatio);

        var rootFailure = isRoot && !fetch.IsSuccess ? $"Start page {item.Url} failed: {fetch.Error}" : null;
        return new PageResult(item, pageId, links, landedOn, rootFailure);
    }

    private static bool IsWwwVariant(string host, string startingHost)
    {
        static string WithoutWww(string h) => h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h;
        return string.Equals(WithoutWww(host), WithoutWww(startingHost), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Polls the job status; a cancel from the API stops the crawl between pages.</summary>
    private async Task WatchForCancellationAsync(Guid jobId, CancellationTokenSource jobCts)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_options.CancellationPollMilliseconds), time);
        try
        {
            while (await timer.WaitForNextTickAsync(jobCts.Token))
            {
                try
                {
                    if (await store.GetStatusAsync(jobId, jobCts.Token) == JobStatus.Canceled)
                    {
                        _canceledByUser = true;
                        await jobCts.CancelAsync();
                        return;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Could not check for cancellation; the crawl continues");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // crawl finished or stopped
        }
    }
}
