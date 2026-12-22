using Crawler.Domain.Links;
using Crawler.Domain.Pages;
using Crawler.Domain.Urls;

namespace Crawler.UnitTests.Pages;

public class PageTreeTests
{
    private static readonly Guid Job = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    // Ids are assigned by the database; set them here the way EF would materialize them.
    private static CrawledPage Page(long id, string url, int depth, long? parent)
    {
        var page = CrawledPage.Crawled(Job, UrlNormalizer.Normalize(url)!, depth, parent, 200, PageLinks.Empty, Now);
        typeof(CrawledPage).GetProperty(nameof(CrawledPage.Id))!.SetValue(page, id);
        return page;
    }

    [Fact]
    public void Builds_the_design_example_tree()
    {
        var pages = new[]
        {
            Page(1, "https://example.com/", 0, null),
            Page(2, "https://example.com/about", 1, 1),
            Page(3, "https://example.com/blog", 1, 1),
            Page(4, "https://example.com/blog/post-1", 2, 3),
            Page(5, "https://example.com/blog/post-2", 2, 3),
        };

        var roots = PageTree.Build(pages.Reverse()); // input order must not matter

        var root = Assert.Single(roots);
        Assert.Equal(1, root.Page.Id);
        Assert.Equal([2L, 3L], root.Children.Select(c => c.Page.Id));
        Assert.Empty(root.Children[0].Children);
        Assert.Equal([4L, 5L], root.Children[1].Children.Select(c => c.Page.Id));
    }

    [Fact]
    public void Siblings_are_sorted_by_url_not_by_save_order()
    {
        var pages = new[]
        {
            Page(1, "https://example.com/", 0, null),
            Page(2, "https://example.com/missing", 1, 1), // saved first because it failed fast
            Page(3, "https://example.com/about", 1, 1),
        };

        var root = Assert.Single(PageTree.Build(pages));

        Assert.Equal([3L, 2L], root.Children.Select(c => c.Page.Id));
    }

    [Fact]
    public void Orphans_become_roots()
    {
        var roots = PageTree.Build([Page(1, "https://example.com/", 0, null), Page(7, "https://example.com/x", 2, 99)]);

        Assert.Equal([1L, 7L], roots.Select(r => r.Page.Id));
    }

    [Fact]
    public void Empty_input_gives_empty_tree()
    {
        Assert.Empty(PageTree.Build([]));
    }
}
