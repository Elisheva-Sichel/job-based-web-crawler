namespace Crawler.Domain.Pages;

/// <summary>Aggregates over a job's pages, for the job details screen.</summary>
public sealed record PageSummary(int TotalPages, int Crawled, int SkippedNotHtml, int Failed, double? AverageDomainLinkRatio)
{
    public static PageSummary Empty { get; } = new(0, 0, 0, 0, null);
}
