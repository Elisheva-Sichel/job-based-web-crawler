using Crawler.Domain.Links;
using Crawler.Infrastructure.Html;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Observability;
using Crawler.Infrastructure.Persistence;
using Crawler.Worker;
using Crawler.Worker.Crawling;
using Crawler.Worker.Fetching;
using Crawler.Worker.Messaging;
using Crawler.Worker.Processing;

// The worker is a web host only so it can expose health endpoints; its work runs in CrawlJobConsumer.
var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

var crawlOptions = config.GetSection(CrawlOptions.SectionName).Get<CrawlOptions>() ?? new CrawlOptions();
builder.Services.Configure<CrawlOptions>(config.GetSection(CrawlOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddCrawlerPersistence(config.GetConnectionString("Crawler"));
builder.Services.AddKafkaMessaging(config);

builder.Services.AddPageFetcher(crawlOptions);
builder.Services.AddSingleton<IHtmlLinkExtractor, HtmlLinkExtractor>();
builder.Services.AddSingleton<ICrawlStore, ScopedCrawlStore>();
builder.Services.AddTransient<CrawlEngine>();
builder.Services.AddSingleton<CrawlJobProcessor>();
builder.Services.AddHostedService<CrawlJobConsumer>();

builder.Services.AddCrawlerHealthChecks();

var app = builder.Build();

app.MapCrawlerHealthEndpoints();

app.Run();
