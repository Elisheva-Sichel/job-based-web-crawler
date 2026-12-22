using System.Net;
using System.Text;

namespace Crawler.IntegrationTests.Support;

/// <summary>
/// An HttpMessageHandler that serves local HTML fixtures as https://example.com, so the real
/// PageFetcher / parser / engine run end-to-end without network access.
/// </summary>
public sealed class FixtureSite : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Uri> _redirects = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase) { "example.com" };
    private int _requestCount;

    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    public int RequestCount => _requestCount;

    /// <summary>The design example: / → /about, /blog → /blog/post-1, /blog/post-2.</summary>
    public static FixtureSite ExampleSite()
    {
        var site = new FixtureSite();
        site.Html("/", File("index.html"));
        site.Html("/about", File("about.html"));
        site.Html("/blog", File("blog.html"));
        site.Html("/blog/post-1", File("post-1.html"));
        site.Html("/blog/post-2", File("post-2.html"));
        return site;
    }

    public FixtureSite Html(string path, string html) =>
        Route(path, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") });

    public FixtureSite Status(string path, HttpStatusCode status) =>
        Route(path, () => new HttpResponseMessage(status));

    public FixtureSite Bytes(string path, string contentType) =>
        Route(path, () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([0x25, 0x50, 0x44, 0x46]) { Headers = { { "Content-Type", contentType } } },
        });

    /// <summary>Simulates a transport-level failure, e.g. a TLS handshake error.</summary>
    public FixtureSite Throw(string path, Exception exception) =>
        Route(path, () => throw exception);

    /// <summary>Serves the same paths on another host too (e.g. www.example.com).</summary>
    public FixtureSite AlsoServe(string host)
    {
        _hosts.Add(host);
        return this;
    }

    /// <summary>
    /// Simulates HttpClientHandler following a redirect: a request for <paramref name="fromUrl"/> is answered
    /// with the page at <paramref name="toUrl"/>, and the response's RequestUri is the final address.
    /// </summary>
    public FixtureSite Redirect(string fromUrl, string toUrl)
    {
        _redirects[new Uri(fromUrl).AbsoluteUri] = new Uri(toUrl);
        return this;
    }

    private FixtureSite Route(string path, Func<HttpResponseMessage> response)
    {
        _routes[path] = response;
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        var uri = request.RequestUri!;
        if (_redirects.TryGetValue(uri.AbsoluteUri, out var target))
        {
            uri = target;
        }

        var response = _hosts.Contains(uri.Host) && _routes.TryGetValue(uri.AbsolutePath, out var route)
            ? route()
            : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = uri == request.RequestUri ? request : new HttpRequestMessage(request.Method, uri);
        return response;
    }

    private static string File(string name) =>
        System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "example-site", name));
}
