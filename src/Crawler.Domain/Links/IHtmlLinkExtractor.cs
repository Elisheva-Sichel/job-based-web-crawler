namespace Crawler.Domain.Links;

/// <summary>Raw &lt;a href&gt; values of a document, plus the URL relative links must be resolved against.</summary>
public sealed record ExtractedLinks(Uri BaseUrl, IReadOnlyList<string> Hrefs);

/// <summary>Port for HTML parsing; implemented in Infrastructure so the domain has no parser dependency.</summary>
public interface IHtmlLinkExtractor
{
    ExtractedLinks Extract(string html, Uri pageUrl);
}
