using Confluent.Kafka;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Healthy when the broker answers and the jobs topic exists.</summary>
internal sealed class KafkaHealthCheck(KafkaOptions options) : IHealthCheck, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    private readonly IAdminClient _admin = new AdminClientBuilder(new AdminClientConfig
    {
        BootstrapServers = options.BootstrapServers,
    }).Build();

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            // GetMetadata is synchronous in Confluent.Kafka; keep it off the request thread.
            var metadata = await Task.Run(() => _admin.GetMetadata(options.JobsTopic, Timeout), cancellationToken);
            var topic = metadata.Topics.SingleOrDefault(t => t.Topic == options.JobsTopic);

            return topic is null || topic.Error.IsError
                ? HealthCheckResult.Unhealthy($"Topic '{options.JobsTopic}' is not available: {topic?.Error.Reason ?? "missing"}")
                : HealthCheckResult.Healthy($"{metadata.Brokers.Count} broker(s), topic '{options.JobsTopic}' has {topic.Partitions.Count} partition(s)");
        }
        catch (Exception ex) when (ex is KafkaException or OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Kafka is unreachable", ex);
        }
    }

    public void Dispose() => _admin.Dispose();
}
