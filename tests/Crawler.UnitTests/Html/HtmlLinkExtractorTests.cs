using Crawler.Infrastructure.Html;

namespace Crawler.UnitTests.Html;

public class HtmlLinkExtractorTests
{
    private static readonly Uri Page = new("https://example.com/docs/index.html");
    private readonly HtmlLinkExtractor _extractor = new();

    [Fact]
    public void Extracts_only_anchor_hrefs()
    {
        const string html = """
            <html><head>
              <link rel="stylesheet" href="/style.css">
              <script src="/app.js"></script>
            </head><body>
              <a href="/a">A</a>
              <a href="b.html">B</a>
              <a>no href</a>
              <img src="/logo.png">
              <A HREF="/upper">upper-case tag</A>
            </body></html>
            """;

        var result = _extractor.Extract(html, Page);

        Assert.Equal(["/a", "b.html", "/upper"], result.Hrefs);
        Assert.Equal(Page, result.BaseUrl);
    }

    [Fact]
    public void Uses_base_href_when_present()
    {
        const string html = """<html><head><base href="/v2/"></head><body><a href="x">x</a></body></html>""";

        var result = _extractor.Extract(html, Page);

        Assert.Equal(new Uri("https://example.com/v2/"), result.BaseUrl);
    }

    [Fact]
    public void Tolerates_broken_html()
    {
        var result = _extractor.Extract("<div><a href='/ok'>ok<p><a href=/unquoted>x", Page);

        // Like browsers, the HTML5 parser re-opens the unclosed <a> inside <p>, so "/ok" can appear twice.
        // PageLinks de-duplicates by normalized URL, so this does not affect the ratio.
        Assert.Equal(["/ok", "/unquoted"], result.Hrefs.Distinct());
    }

    [Fact]
    public void Empty_document_has_no_links()
    {
        Assert.Empty(_extractor.Extract("", Page).Hrefs);
    }
}
