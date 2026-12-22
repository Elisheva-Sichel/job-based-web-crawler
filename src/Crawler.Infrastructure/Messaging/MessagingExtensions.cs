using Crawler.Domain.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Crawler.Infrastructure.Messaging;

public static class MessagingExtensions
{
    public static KafkaOptions AddKafkaMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>() ?? new KafkaOptions();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(options);
        services.AddSingleton<IKafkaPublisher, KafkaPublisher>();
        services.AddSingleton<ICrawlJobQueue, KafkaCrawlJobQueue>();
        services.AddSingleton<KafkaHealthCheck>();
        return options;
    }
}
