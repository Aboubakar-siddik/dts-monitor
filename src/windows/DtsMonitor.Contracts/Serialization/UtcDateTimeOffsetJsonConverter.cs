using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DtsMonitor.Contracts.Serialization;

/// <summary>
/// Écrit les dates au format ISO 8601 en UTC terminé par « Z », comme l'exige le contrat,
/// et refuse à la lecture toute date sans fuseau explicite.
/// </summary>
public sealed class UtcDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    private const string WriteFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    /// <inheritdoc />
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        if (string.IsNullOrEmpty(text) || !(text.EndsWith('Z') || text.EndsWith('z')))
        {
            throw new JsonException("Date attendue au format UTC terminé par « Z ».");
        }

        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value))
        {
            throw new JsonException("Date illisible.");
        }

        return value;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.UtcDateTime.ToString(WriteFormat, CultureInfo.InvariantCulture));
    }
}
