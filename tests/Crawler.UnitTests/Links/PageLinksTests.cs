using Crawler.Domain.Links;

namespace Crawler.UnitTests.Links;

public class PageLinksTests
{
    private static readonly Uri Root = new("https://example.com/");
    private const string Host = "example.com";

    [Fact]
    public void Root_page_example_from_the_design()
    {
        // mailto ignored; "/blog#top" == "/blog"; absolute and relative "/about" are the same link
        var links = PageLinks.Analyze(
        [
            "/about",
            "/blog#top",
            "https://example.com/about",
            "https://github.com/example",
            "mailto:info@example.com",
            "/blog",
        ], Root, Host);

        Assert.Equal(3, links.TotalCount);
        Assert.Equal(2, links.InternalCount);
        Assert.Equal(2d / 3, links.DomainLinkRatio, precision: 10);
        Assert.Equal(
            ["https://example.com/about", "https://example.com/blog"],
            links.InternalUrls.Select(u => u.Value));
    }

    [Fact]
    public void No_links_gives_zero()
    {
        var links = PageLinks.Analyze([], Root, Host);

        Assert.Equal(0, links.TotalCount);
        Assert.Equal(0d, links.DomainLinkRatio);
    }

    [Fact]
    public void Only_ignored_links_gives_zero()
    {
        var links = PageLinks.Analyze(["mailto:a@b.com", "tel:123", "javascript:void(0)", ""], Root, Host);

        Assert.Equal(0, links.TotalCount);
        Assert.Equal(0d, links.DomainLinkRatio);
    }

    [Fact]
    public void All_internal_gives_one()
    {
        var links = PageLinks.Analyze(["/a", "/b", "https://EXAMPLE.com/c"], Root, Host);

        Assert.Equal(1d, links.DomainLinkRatio);
    }

    [Fact]
    public void All_external_gives_zero()
    {
        var links = PageLinks.Analyze(["https://a.com/", "https://b.com/"], Root, Host);

        Assert.Equal(2, links.TotalCount);
        Assert.Equal(0d, links.DomainLinkRatio);
    }

    [Theory]
    [InlineData("https://www.example.com/")]
    [InlineData("https://blog.example.com/")]
    [InlineData("https://example.com.evil.org/")]
    public void Other_hosts_including_subdomains_are_external(string href)
    {
        var links = PageLinks.Analyze([href], Root, Host);

        Assert.False(links.Links.Single().IsInternal);
    }

    [Fact]
    public void Different_scheme_or_port_on_same_host_is_internal()
    {
        var links = PageLinks.Analyze(["http://example.com/a", "https://example.com:8443/b"], Root, Host);

        Assert.All(links.Links, l => Assert.True(l.IsInternal));
    }

    [Fact]
    public void Every_internal_host_counts_when_the_start_page_redirected()
    {
        string[] hrefs = ["https://example.com/a", "https://www.example.com/b", "https://blog.example.com/c", "https://other.org/"];

        var links = PageLinks.Analyze(hrefs, Root, ["example.com", "www.example.com"]);

        Assert.Equal(2, links.InternalCount);
        Assert.Equal(0.5, links.DomainLinkRatio);
    }

    [Fact]
    public void Ratio_uses_the_job_starting_host_not_the_page_host()
    {
        var page = new Uri("https://blog.example.com/post");
        string[] hrefs = ["https://example.com/about", "/x"];

        Assert.Equal(0.5, PageLinks.Analyze(hrefs, page, "example.com").DomainLinkRatio);
        Assert.Equal(0.5, PageLinks.Analyze(hrefs, page, "blog.example.com").DomainLinkRatio);
        Assert.Equal(0d, PageLinks.Analyze(hrefs, page, "other.com").DomainLinkRatio);
    }

    [Theory]
    [InlineData(0, 0, 0d)]
    [InlineData(1, 4, 0.25)]
    [InlineData(4, 4, 1d)]
    public void Calculate(int internalCount, int total, double expected)
    {
        Assert.Equal(expected, PageLinks.Calculate(internalCount, total));
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(-1, 4)]
    [InlineData(0, -1)]
    public void Calculate_rejects_impossible_counts(int internalCount, int total)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PageLinks.Calculate(internalCount, total));
    }
}
