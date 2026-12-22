using System.Text.Json.Serialization;
using Crawler.Api.Application;
using Crawler.Api.Endpoints;
using Crawler.Api.Http;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Observability;
using Crawler.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddCrawlerPersistence(config.GetConnectionString("Crawler"));
builder.Services.AddKafkaMessaging(config);
builder.Services.Configure<CrawlLimitsOptions>(config.GetSection(CrawlLimitsOptions.SectionName));
builder.Services.AddScoped<JobCommands>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCrawlerHealthChecks();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? [])
          .AllowAnyHeader()
          .AllowAnyMethod()
          .WithExposedHeaders(CorrelationId.HeaderName, "Location")));

var app = builder.Build();

// `dotnet Crawler.Api.dll --migrate` applies migrations and exits. docker compose runs this once as the
// "migrator" service before the API and Worker start, so two processes never race to migrate.
if (args.Contains("--migrate"))
{
    await app.Services.MigrateCrawlerDatabaseAsync();
    app.Logger.LogInformation("Database migrated");
    return;
}

if (config.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateCrawlerDatabaseAsync();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseCors();
app.UseSwagger();
app.UseSwaggerUI();

app.MapCrawlerHealthEndpoints();
app.MapJobEndpoints();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();

/// <summary>Exposed for WebApplicationFactory-based tests.</summary>
public partial class Program;
