using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public sealed class CrawlerDbContext(DbContextOptions<CrawlerDbContext> options) : DbContext(options)
{
    public DbSet<CrawlJob> Jobs => Set<CrawlJob>();

    public DbSet<CrawledPage> Pages => Set<CrawledPage>();

    public DbSet<PageEdge> Edges => Set<PageEdge>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CrawlerDbContext).Assembly);
}
