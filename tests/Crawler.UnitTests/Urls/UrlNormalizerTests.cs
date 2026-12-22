using Crawler.Domain.Urls;

namespace Crawler.UnitTests.Urls;

public class UrlNormalizerTests
{
    private static readonly Uri Page = new("https://example.com/blog/post-1");

    [Theory]
    [InlineData("/about", "https://example.com/about")]
    [InlineData("post-2", "https://example.com/blog/post-2")]
    [InlineData("./post-2", "https://example.com/blog/post-2")]
    [InlineData("../about", "https://example.com/about")]
    [InlineData("../../../about", "https://example.com/about")]
    [InlineData("//cdn.example.org/lib", "https://cdn.example.org/lib")]
    [InlineData("?page=2", "https://example.com/blog/post-1?page=2")]
    [InlineData("https://other.com/x", "https://other.com/x")]
    public void Resolves_relative_and_absolute_links(string href, string expected)
    {
        Assert.Equal(expected, UrlNormalizer.Normalize(href, Page)?.Value);
    }

    [Theory]
    [InlineData("#top", "https://example.com/blog/post-1")]
    [InlineData("/about#team", "https://example.com/about")]
    [InlineData("/about?x=1#team", "https://example.com/about?x=1")]
    [InlineData("#", "https://example.com/blog/post-1")]
    public void Drops_fragment(string href, string expected)
    {
        Assert.Equal(expected, UrlNormalizer.Normalize(href, Page)?.Value);
    }

    [Theory]
    [InlineData("HTTPS://Example.COM/About", "https://example.com/About")]
    [InlineData("https://example.com:443/a", "https://example.com/a")]
    [InlineData("http://example.com:80/a", "http://example.com/a")]
    [InlineData("http://example.com:8080/a", "http://example.com:8080/a")]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://example.com/a?", "https://example.com/a")]
    [InlineData("https://user:pass@example.com/a", "https://example.com/a")]
    [InlineData("  https://example.com/a  ", "https://example.com/a")]
    [InlineData("https://example.com/a/./b/../c", "https://example.com/a/c")]
    [InlineData("https://example.com/a b", "https://example.com/a%20b")]
    public void Canonicalizes_absolute_urls(string input, string expected)
    {
        Assert.Equal(expected, UrlNormalizer.Normalize(input)?.Value);
    }

    [Fact]
    public void Keeps_trailing_slash_and_path_case_significant()
    {
        Assert.NotEqual(UrlNormalizer.Normalize("https://example.com/a")!.Value, UrlNormalizer.Normalize("https://example.com/a/")!.Value);
        Assert.NotEqual(UrlNormalizer.Normalize("https://example.com/a")!.Value, UrlNormalizer.Normalize("https://example.com/A")!.Value);
    }

    [Theory]
    [InlineData("mailto:info@example.com")]
    [InlineData("tel:+123456")]
    [InlineData("javascript:void(0)")]
    [InlineData("ftp://example.com/file")]
    [InlineData("data:text/html,hi")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Rejects_non_http_and_empty_links(string? href)
    {
        Assert.Null(UrlNormalizer.Normalize(href, Page));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("/relative/path")]
    [InlineData("not a url")]
    [InlineData("mailto:a@b.com")]
    public void Rejects_non_absolute_http_input(string input)
    {
        Assert.Null(UrlNormalizer.Normalize(input));
    }

    [Fact]
    public void Rejects_urls_longer_than_max_length()
    {
        var longPath = new string('a', UrlNormalizer.MaxLength);

        Assert.Null(UrlNormalizer.Normalize("/" + longPath, Page));
    }

    [Fact]
    public void Exposes_lower_case_host()
    {
        Assert.Equal("example.com", UrlNormalizer.Normalize("https://EXAMPLE.com/x")!.Host);
    }
}
