using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Crawler.Domain.Urls;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Crawler.Infrastructure.Persistence;

// Column names are snake_case via UseSnakeCaseNamingConvention(); table names are set explicitly.

internal sealed class CrawlJobConfiguration : IEntityTypeConfiguration<CrawlJob>
{
    public void Configure(EntityTypeBuilder<CrawlJob> job)
    {
        job.ToTable("jobs", table =>
        {
            table.HasCheckConstraint("ck_jobs_status", "status IN ('Pending','Running','Completed','Failed','Canceled')");
            table.HasCheckConstraint("ck_jobs_max_depth", $"max_depth BETWEEN 0 AND {CrawlJob.MaxAllowedDepth}");
            table.HasCheckConstraint("ck_jobs_progress", "pages_processed <= pages_discovered");
        });

        job.HasKey(j => j.Id);
        job.Property(j => j.Id).ValueGeneratedNever();
        job.Property(j => j.Url).HasMaxLength(UrlNormalizer.MaxLength);
        job.Property(j => j.StartingHost).HasMaxLength(255);
        job.Property(j => j.Status).HasConversion<string>().HasMaxLength(16);
        job.Property(j => j.FailureReason).HasMaxLength(CrawlJob.MaxFailureReasonLength);
        job.Ignore(j => j.IsTerminal);

        // Postgres system column xmin as optimistic concurrency token: no extra column, bumps on every update.
        job.Property<uint>("Version").IsRowVersion();

        // History: ORDER BY created_at DESC, id DESC (id breaks ties so paging is stable).
        job.HasIndex(j => new { j.CreatedAt, j.Id })
           .IsDescending()
           .HasDatabaseName("ix_jobs_created_at_id");
    }
}

internal sealed class CrawledPageConfiguration : IEntityTypeConfiguration<CrawledPage>
{
    public void Configure(EntityTypeBuilder<CrawledPage> page)
    {
        page.ToTable("pages", table =>
        {
            table.HasCheckConstraint("ck_pages_status", "status IN ('Crawled','SkippedNotHtml','Failed')");
            table.HasCheckConstraint("ck_pages_ratio", "domain_link_ratio IS NULL OR domain_link_ratio BETWEEN 0 AND 1");
        });

        page.HasKey(p => p.Id);
        page.Property(p => p.Id).UseIdentityAlwaysColumn();
        page.Property(p => p.Url).HasMaxLength(UrlNormalizer.MaxLength);
        page.Property(p => p.Status).HasConversion<string>().HasMaxLength(16);
        page.Property(p => p.Error).HasMaxLength(CrawledPage.MaxErrorLength);

        // Idempotency key for upserts. Also serves "all pages of a job" (job_id is the leading column).
        page.HasIndex(p => new { p.JobId, p.Url })
            .IsUnique()
            .HasDatabaseName("ux_pages_job_id_url");

        page.HasOne<CrawlJob>()
            .WithMany()
            .HasForeignKey(p => p.JobId)
            .OnDelete(DeleteBehavior.Cascade);

        page.HasOne<CrawledPage>()
            .WithMany()
            .HasForeignKey(p => p.ParentPageId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class PageEdgeConfiguration : IEntityTypeConfiguration<PageEdge>
{
    public void Configure(EntityTypeBuilder<PageEdge> edge)
    {
        edge.ToTable("page_edges");

        // Natural key = idempotency key. Leading (job_id, from_page_id) serves "links of a page".
        edge.HasKey(e => new { e.JobId, e.FromPageId, e.ToUrl });
        edge.Property(e => e.ToUrl).HasMaxLength(UrlNormalizer.MaxLength);

        edge.HasOne<CrawlJob>()
            .WithMany()
            .HasForeignKey(e => e.JobId)
            .OnDelete(DeleteBehavior.Cascade);

        edge.HasOne<CrawledPage>()
            .WithMany()
            .HasForeignKey(e => e.FromPageId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
