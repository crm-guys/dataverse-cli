using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Writes the JSON documents of <c>--json</c> output.</summary>
internal static class CliJson
{
    /// <summary>
    /// Gets the serializer options of all JSON output: camel case, indented, enums as strings, and
    /// no escaping beyond what JSON requires.
    /// </summary>
    internal static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Writes one JSON document followed by a line break.</summary>
    /// <param name="writer">The writer, normally standard output.</param>
    /// <param name="document">The document.</param>
    internal static void Write(TextWriter writer, object document)
    {
        writer.WriteLine(JsonSerializer.Serialize(document, Options));
    }
}
