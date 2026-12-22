using Crawler.Domain.Jobs;

namespace Crawler.Domain;

/// <summary>Input broke a business rule. The API maps it to 400 with the field name.</summary>
public sealed class DomainValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>Someone else changed the entity since it was read (optimistic concurrency). Reload and decide again.</summary>
public sealed class ConcurrencyConflictException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A job was asked to move to a status its current status does not allow. The API maps it to 409.</summary>
public sealed class InvalidJobTransitionException(Guid jobId, JobStatus from, JobStatus to)
    : Exception($"Job {jobId} cannot move from {from} to {to}.")
{
    public Guid JobId { get; } = jobId;
    public JobStatus From { get; } = from;
    public JobStatus To { get; } = to;
}
