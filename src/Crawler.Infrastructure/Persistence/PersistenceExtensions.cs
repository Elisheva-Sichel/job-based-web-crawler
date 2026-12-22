using Crawler.Domain.Jobs;
using Crawler.Domain.Pages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.Infrastructure.Persistence;

public static class PersistenceExtensions
{
    public static IServiceCollection AddCrawlerPersistence(this IServiceCollection services, string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Connection string 'Crawler' is not configured.");
        }

        services.AddDbContext<CrawlerDbContext>(options => Configure(options, connectionString));
        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<IPageStore, PageStore>();
        return services;
    }

    public static async Task MigrateCrawlerDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
        await db.Database.MigrateAsync(ct);
    }

    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(maxRetryCount: 3))
            .UseSnakeCaseNamingConvention();
}

/// <summary>Used only by `dotnet ef` at design time to create migrations.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CrawlerDbContext>
{
    public CrawlerDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CrawlerDbContext>();
        PersistenceExtensions.Configure(options, "Host=localhost;Port=5432;Database=crawler;Username=crawler;Password=crawler");
        return new CrawlerDbContext(options.Options);
    }
}
