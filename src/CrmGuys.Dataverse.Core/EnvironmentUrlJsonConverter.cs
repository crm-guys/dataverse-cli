using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core;

/// <summary>Reads and writes an <see cref="EnvironmentUrl"/> as a JSON string.</summary>
internal sealed class EnvironmentUrlJsonConverter : JsonConverter<EnvironmentUrl>
{
    /// <inheritdoc/>
    public override EnvironmentUrl Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return EnvironmentUrl.TryParse(value, out var url)
            ? url
            : throw new JsonException($"'{value}' is not a valid environment URL.");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, EnvironmentUrl value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value.ToString());
    }
}
