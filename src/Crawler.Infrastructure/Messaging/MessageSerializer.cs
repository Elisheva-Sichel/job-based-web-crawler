using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crawler.Infrastructure.Messaging;

public static class MessageSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize<T>(T message) => JsonSerializer.Serialize(message, Options);

    /// <summary>Throws <see cref="JsonException"/> on malformed JSON; returns null for a JSON "null".</summary>
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}
