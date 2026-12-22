namespace Crawler.Infrastructure.Observability;

/// <summary>Names used in log scopes and HTTP headers, so logs from API and Worker can be joined.</summary>
public static class CorrelationId
{
    public const string HeaderName = "X-Correlation-Id";
    public const string LogProperty = "CorrelationId";
    public const string JobIdLogProperty = "JobId";

    public static string New() => Guid.NewGuid().ToString("N");

    /// <summary>Accepts a caller-supplied id only if it is short and printable, to keep logs safe.</summary>
    public static string FromHeaderOrNew(string? header) =>
        !string.IsNullOrWhiteSpace(header) && header.Length <= 64 && header.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.')
            ? header
            : New();
}
