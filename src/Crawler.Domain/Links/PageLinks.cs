using Crawler.Domain.Urls;

namespace Crawler.Domain.Links;

public sealed record OutgoingLink(NormalizedUrl Url, bool IsInternal);

/// <summary>
/// The outgoing links of one page, after normalization, and the Domain Link Ratio computed from them.
/// Links are counted once per distinct normalized URL; non-http(s) links are not counted at all.
/// </summary>
public sealed class PageLinks
{
    private PageLinks(IReadOnlyList<OutgoingLink> links)
    {
        Links = links;
        InternalCount = links.Count(l => l.IsInternal);
        DomainLinkRatio = Calculate(InternalCount, links.Count);
    }

    public static PageLinks Empty { get; } = new([]);

    public IReadOnlyList<OutgoingLink> Links { get; }

    public int TotalCount => Links.Count;

    public int InternalCount { get; }

    /// <summary>Internal links / all links, in [0, 1]. 0 when the page has no links.</summary>
    public double DomainLinkRatio { get; }

    public IEnumerable<NormalizedUrl> InternalUrls => Links.Where(l => l.IsInternal).Select(l => l.Url);

    /// <param name="hrefs">Raw href values as written in the HTML.</param>
    /// <param name="baseUrl">The page URL, or its &lt;base href&gt; when present.</param>
    /// <param name="startingHost">Host of the job's initial URL.</param>
    public static PageLinks Analyze(IEnumerable<string?> hrefs, Uri baseUrl, string startingHost)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startingHost);
        return Analyze(hrefs, baseUrl, [startingHost]);
    }

    /// <param name="hrefs">Raw href values as written in the HTML.</param>
    /// <param name="baseUrl">The page URL, or its &lt;base href&gt; when present.</param>
    /// <param name="internalHosts">
    /// Hosts that count as "internal": the starting host, plus the host the start page redirected to, if any.
    /// </param>
    public static PageLinks Analyze(IEnumerable<string?> hrefs, Uri baseUrl, IReadOnlyCollection<string> internalHosts)
    {
        ArgumentNullException.ThrowIfNull(hrefs);
        ArgumentNullException.ThrowIfNull(internalHosts);
        if (internalHosts.Count == 0)
        {
            throw new ArgumentException("At least one internal host is required.", nameof(internalHosts));
        }

        var links = hrefs
            .Select(href => UrlNormalizer.Normalize(href, baseUrl))
            .OfType<NormalizedUrl>()
            .DistinctBy(url => url.Value)
            .Select(url => new OutgoingLink(url, internalHosts.Any(url.IsOnHost)))
            .ToList();

        return new PageLinks(links);
    }

    public static double Calculate(int internalCount, int totalCount)
    {
        if (totalCount < 0 || internalCount < 0 || internalCount > totalCount)
        {
            throw new ArgumentOutOfRangeException(nameof(internalCount), "Counts must satisfy 0 <= internal <= total.");
        }

        return totalCount == 0 ? 0d : (double)internalCount / totalCount;
    }
}
