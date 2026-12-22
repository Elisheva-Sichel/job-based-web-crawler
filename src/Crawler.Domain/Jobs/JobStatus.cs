namespace Crawler.Domain.Jobs;

public enum JobStatus
{
    Pending = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
    Canceled = 4,
}

public static class JobStatusRules
{
    /// <summary>
    /// Pending → Running | Failed | Canceled
    /// Running → Completed | Failed | Canceled
    /// Completed, Failed, Canceled are terminal.
    /// </summary>
    public static bool CanMove(JobStatus from, JobStatus to) => (from, to) switch
    {
        (JobStatus.Pending, JobStatus.Running or JobStatus.Failed or JobStatus.Canceled) => true,
        (JobStatus.Running, JobStatus.Completed or JobStatus.Failed or JobStatus.Canceled) => true,
        _ => false,
    };

    public static bool IsTerminal(this JobStatus status) =>
        status is JobStatus.Completed or JobStatus.Failed or JobStatus.Canceled;
}
