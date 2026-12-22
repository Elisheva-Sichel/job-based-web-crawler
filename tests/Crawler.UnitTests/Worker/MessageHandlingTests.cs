using Crawler.Infrastructure.Messaging;
using Crawler.Worker.Crawling;
using Crawler.Worker.Messaging;
using Crawler.Worker.Processing;
using Microsoft.EntityFrameworkCore.Storage;

namespace Crawler.UnitTests.Worker;

public class MessageHandlingTests
{
    [Fact]
    public void Valid_message_round_trips()
    {
        var original = new CrawlJobRequested { MessageId = Guid.NewGuid(), JobId = Guid.NewGuid(), Url = "https://example.com/", MaxDepth = 2, MaxPages = 200, CorrelationId = "c1" };

        Assert.True(CrawlJobConsumer.TryParse(MessageSerializer.Serialize(original), out var parsed, out _));
        Assert.Equal(original, parsed);
    }

    [Theory]
    [InlineData("not json", "malformed JSON")]
    [InlineData("", "empty payload")]
    [InlineData("null", "empty payload")]
    [InlineData("""{ "schemaVersion": 1 }""", "missing jobId")]
    [InlineData("""{ "schemaVersion": 2, "jobId": "8d3c3f9e-1b7a-4a59-9d0b-2f3a1c9e5b11" }""", "unsupported schema version 2")]
    [InlineData("""{ "schemaVersion": 1, "jobId": "8d3c3f9e-1b7a-4a59-9d0b-2f3a1c9e5b11", "attempt": 0 }""", "invalid attempt")]
    public void Poison_messages_are_rejected_with_a_reason(string json, string reason)
    {
        Assert.False(CrawlJobConsumer.TryParse(json, out _, out var error));
        Assert.StartsWith(reason, error);
    }

    [Fact]
    public void Next_attempt_increments_and_sets_backoff()
    {
        var now = DateTimeOffset.UnixEpoch;
        var first = new CrawlJobRequested { MessageId = Guid.NewGuid(), JobId = Guid.NewGuid() };

        var retry = first.NextAttempt(TimeSpan.FromSeconds(5), "boom", now);

        Assert.Equal(2, retry.Attempt);
        Assert.Equal(now.AddSeconds(5), retry.NotBefore);
        Assert.Equal(first.JobId, retry.JobId);
        Assert.NotEqual(first.MessageId, retry.MessageId);
    }

    public static TheoryData<Exception, bool> Failures => new()
    {
        { new TransientCrawlException("root down"), true },
        { new TimeoutException(), true },
        { new RetryLimitExceededException("db", new Exception()), true },
        { new InvalidOperationException("wrapper", new TimeoutException()), true },
        { new UnknownJobException(Guid.NewGuid()), false },
        { new InvalidOperationException("bug"), false },
        { new NullReferenceException(), false },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void Classifies_transient_vs_permanent(Exception ex, bool transient)
    {
        Assert.Equal(transient, FailureClassifier.IsTransient(ex));
    }
}
