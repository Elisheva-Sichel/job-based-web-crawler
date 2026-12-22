namespace Crawler.Domain.Pages;

public sealed record PageTreeNode(CrawledPage Page, IReadOnlyList<PageTreeNode> Children);

/// <summary>
/// Builds the result tree from the flat page list using each page's first-discovery parent.
/// Pages whose parent is missing become roots, so a partial result (failed / canceled job) still renders.
/// Siblings are sorted by URL: page ids follow the order parallel fetches finished, which is not meaningful.
/// </summary>
public static class PageTree
{
    public static IReadOnlyList<PageTreeNode> Build(IEnumerable<CrawledPage> pages)
    {
        var all = pages.ToList();
        var ids = all.Select(p => p.Id).ToHashSet();
        var childrenByParent = all
            .Where(p => p.ParentPageId is not null && ids.Contains(p.ParentPageId.Value))
            .ToLookup(p => p.ParentPageId!.Value);

        var visited = new HashSet<long>();

        PageTreeNode ToNode(CrawledPage page)
        {
            visited.Add(page.Id);
            var children = childrenByParent[page.Id]
                .Where(child => !visited.Contains(child.Id)) // defensive: a corrupt cycle cannot recurse forever
                .OrderBy(child => child.Url, StringComparer.Ordinal)
                .Select(ToNode)
                .ToList();
            return new PageTreeNode(page, children);
        }

        return all
            .Where(p => p.ParentPageId is null || !ids.Contains(p.ParentPageId.Value))
            .OrderBy(p => p.Depth)
            .ThenBy(p => p.Url, StringComparer.Ordinal)
            .Select(ToNode)
            .ToList();
    }
}
