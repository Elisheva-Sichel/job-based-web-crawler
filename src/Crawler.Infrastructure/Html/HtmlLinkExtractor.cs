using AngleSharp.Html.Parser;
using Crawler.Domain.Links;

namespace Crawler.Infrastructure.Html;

/// <summary>
/// Extracts &lt;a href&gt; values with AngleSharp (a spec-compliant parser, tolerant of broken HTML).
/// Only anchors count as links: &lt;link&gt;, &lt;script&gt;, &lt;img&gt; are resources, not navigation.
/// Honors &lt;base href&gt; for resolving relative links.
/// </summary>
public sealed class HtmlLinkExtractor : IHtmlLinkExtractor
{
    public ExtractedLinks Extract(string html, Uri pageUrl)
    {
        ArgumentNullException.ThrowIfNull(pageUrl);

        // HtmlParser is cheap to create and not documented as thread-safe, so one per call.
        var document = new HtmlParser().ParseDocument(html ?? string.Empty);

        var hrefs = document.QuerySelectorAll("a[href]")
            .Select(anchor => anchor.GetAttribute("href"))
            .OfType<string>()
            .ToList();

        return new ExtractedLinks(ResolveBaseUrl(document.QuerySelector("base[href]")?.GetAttribute("href"), pageUrl), hrefs);
    }

    private static Uri ResolveBaseUrl(string? baseHref, Uri pageUrl) =>
        !string.IsNullOrWhiteSpace(baseHref) && Uri.TryCreate(pageUrl, baseHref.Trim(), out var baseUrl) && baseUrl.IsAbsoluteUri
            ? baseUrl
            : pageUrl;
}
