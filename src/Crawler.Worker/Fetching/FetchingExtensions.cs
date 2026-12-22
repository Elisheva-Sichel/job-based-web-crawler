using System.Net;
using System.Security.Authentication;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Crawler.Worker.Fetching;

public static class FetchingExtensions
{
    /// <summary>
    /// Outer total timeout → retry (exponential + jitter, honors Retry-After) → per-attempt timeout.
    /// The default retry predicate covers HttpRequestException, attempt timeouts, 408, 429 and 5xx.
    /// No circuit breaker: one client serves every crawled host, so one bad site must not block the others.
    /// </summary>
    public static IServiceCollection AddPageFetcher(this IServiceCollection services, CrawlOptions options)
    {
        var attemptTimeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);

        services
            .AddHttpClient<IPageFetcher, PageFetcher>(client =>
            {
                client.Timeout = Timeout.InfiniteTimeSpan; // the pipeline owns timeouts
                client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
                client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml;q=0.9,*/*;q=0.1");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2), // pick up DNS changes
            })
            .AddResilienceHandler("crawl-http", pipeline =>
            {
                pipeline.AddTimeout(attemptTimeout * (options.HttpRetryCount + 1) + TimeSpan.FromSeconds(5));
                pipeline.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = options.HttpRetryCount,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    Delay = TimeSpan.FromMilliseconds(500),
                    ShouldHandle = args => ValueTask.FromResult(ShouldRetry(args.Outcome)),
                });
                pipeline.AddTimeout(attemptTimeout);
            });

        return services;
    }

    /// <summary>
    /// The standard transient predicate (network errors, timeouts, 408, 429, 5xx) minus TLS failures:
    /// an HttpRequestException caused by a failed certificate validation is permanent.
    /// </summary>
    public static bool ShouldRetry(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception is not HttpRequestException tls || !IsTlsFailure(tls)
            ? HttpClientResiliencePredicates.IsTransient(outcome)
            : false;

    public static bool IsTlsFailure(HttpRequestException ex) => ex.InnerException is AuthenticationException;
}
