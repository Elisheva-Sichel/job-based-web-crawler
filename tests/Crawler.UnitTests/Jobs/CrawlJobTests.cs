using Crawler.Domain;
using Crawler.Domain.Jobs;

namespace Crawler.UnitTests.Jobs;

public class CrawlJobTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    private static CrawlJob NewJob() => CrawlJob.Create("https://Example.com/start#x", null, 200, T0);

    [Fact]
    public void Create_normalizes_url_and_applies_defaults()
    {
        var job = NewJob();

        Assert.NotEqual(Guid.Empty, job.Id);
        Assert.Equal("https://example.com/start", job.Url);
        Assert.Equal("example.com", job.StartingHost);
        Assert.Equal(CrawlJob.DefaultMaxDepth, job.MaxDepth);
        Assert.Equal(JobStatus.Pending, job.Status);
        Assert.Equal(T0, job.CreatedAt);
        Assert.Null(job.StartedAt);
    }

    [Theory]
    [InlineData("ftp://example.com", 2, "url")]
    [InlineData("example.com", 2, "url")]
    [InlineData("https://example.com", -1, "maxDepth")]
    [InlineData("https://example.com", 6, "maxDepth")]
    public void Create_rejects_invalid_input(string url, int depth, string field)
    {
        var ex = Assert.Throws<DomainValidationException>(() => CrawlJob.Create(url, depth, 200, T0));
        Assert.Equal(field, ex.Field);
    }

    [Fact]
    public void Start_is_idempotent_and_keeps_first_start_time()
    {
        var job = NewJob();

        job.Start(T0.AddSeconds(1));
        job.Start(T0.AddSeconds(5));

        Assert.Equal(JobStatus.Running, job.Status);
        Assert.Equal(T0.AddSeconds(1), job.StartedAt);
    }

    [Fact]
    public void Complete_sets_completion_time()
    {
        var job = NewJob();
        job.Start(T0.AddSeconds(1));

        job.Complete(T0.AddSeconds(9));

        Assert.Equal(JobStatus.Completed, job.Status);
        Assert.Equal(T0.AddSeconds(9), job.CompletedAt);
        Assert.True(job.IsTerminal);
    }

    [Fact]
    public void Fail_records_reason()
    {
        var job = NewJob();
        job.Start(T0);

        job.Fail(new string('x', 5000), T0.AddSeconds(2));

        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal(CrawlJob.MaxFailureReasonLength, job.FailureReason!.Length);
    }

    [Fact]
    public void Pending_job_can_be_canceled()
    {
        var job = NewJob();

        job.Cancel(T0.AddSeconds(1));

        Assert.Equal(JobStatus.Canceled, job.Status);
    }

    [Fact]
    public void Pending_job_cannot_complete_without_starting()
    {
        Assert.Throws<InvalidJobTransitionException>(() => NewJob().Complete(T0));
    }

    [Theory]
    [InlineData(JobStatus.Completed)]
    [InlineData(JobStatus.Failed)]
    [InlineData(JobStatus.Canceled)]
    public void Terminal_statuses_allow_no_transition(JobStatus terminal)
    {
        foreach (var target in Enum.GetValues<JobStatus>())
        {
            Assert.False(JobStatusRules.CanMove(terminal, target));
        }
    }

    [Fact]
    public void Completed_job_cannot_be_restarted()
    {
        var job = NewJob();
        job.Start(T0);
        job.Complete(T0);

        Assert.Throws<InvalidJobTransitionException>(() => job.Start(T0));
    }

    [Fact]
    public void RecordProgress_rejects_processed_above_discovered()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewJob().RecordProgress(3, 4));
    }
}
