namespace Crawler.Domain.Urls;

/// <summary>
/// An absolute http(s) URL in canonical form. Two links that point to the same resource
/// produce equal <see cref="Value"/>s, so Value is what we de-duplicate and store on.
/// Only <see cref="UrlNormalizer"/> creates instances.
/// </summary>
public sealed record NormalizedUrl
{
    internal NormalizedUrl(string value, string host)
    {
        Value = value;
        Host = host;
    }

    public string Value { get; }

    /// <summary>Lower-case host, without port.</summary>
    public string Host { get; }

    public Uri ToUri() => new(Value, UriKind.Absolute);

    public bool IsOnHost(string host) => string.Equals(Host, host, StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Value;
}
