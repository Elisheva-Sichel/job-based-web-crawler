using Crawler.Worker.Crawling;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Crawler.Worker.Messaging;

/// <summary>
/// Transient = the same message may succeed later → retry topic.
/// Everything else (bugs, unknown job, invalid data) is permanent → DLQ immediately.
/// </summary>
public static class FailureClassifier
{
    public static bool IsTransient(Exception ex) => ex switch
    {
        TransientCrawlException => true,                     // start page unreachable / 5xx / timeout
        NpgsqlException npgsql => npgsql.IsTransient,        // connection lost, server restarting, ...
        RetryLimitExceededException => true,                 // EF retried DB errors and gave up for now
        TimeoutException => true,
        Confluent.Kafka.KafkaException kafka => !kafka.Error.IsFatal,
        _ when ex.InnerException is not null => IsTransient(ex.InnerException),
        _ => false,
    };
}
