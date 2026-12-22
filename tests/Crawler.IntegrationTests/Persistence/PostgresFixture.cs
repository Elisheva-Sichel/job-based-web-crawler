using Crawler.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Crawler.IntegrationTests.Persistence;

/// <summary>One disposable Postgres container per test run, migrated with the real EF migrations. Needs Docker.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();

    public IServiceProvider Services { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        Services = new ServiceCollection()
            .AddLogging()
            .AddCrawlerPersistence(_container.GetConnectionString())
            .BuildServiceProvider();
        await Services.MigrateCrawlerDatabaseAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    /// <summary>A fresh scope = a fresh DbContext, like one request or one worker operation.</summary>
    public T Get<T>(out AsyncServiceScope scope) where T : notnull
    {
        scope = Services.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<T>();
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
