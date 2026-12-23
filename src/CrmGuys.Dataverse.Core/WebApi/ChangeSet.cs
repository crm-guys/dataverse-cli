using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Writes a <c>$batch</c> request with one change set and reads its error answer.</summary>
internal static partial class ChangeSet
{
    /// <summary>The most operations Dataverse accepts in one batch.</summary>
    internal const int MaxOperations = 1000;

    // the default encoder escapes '+', which makes the base64 content of an assembly longer
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Creates the body of the batch request.</summary>
    /// <param name="operations">The operations, in the order Dataverse runs them.</param>
    /// <param name="baseAddress">The address of the Web API.</param>
    /// <returns>The multipart content; every operation carries its 1-based position as <c>Content-ID</c>.</returns>
    internal static HttpContent CreateContent(IReadOnlyList<ChangeSetOperation> operations, Uri baseAddress)
    {
        var batch = $"batch_{Guid.NewGuid():N}";
        var changeSet = $"changeset_{Guid.NewGuid():N}";
        var text = new StringBuilder();
        Line($"--{batch}");
        Line($"Content-Type: multipart/mixed; boundary={changeSet}");
        Line();
        for (var i = 0; i < operations.Count; i++)
        {
            var operation = operations[i];
            Line($"--{changeSet}");
            Line("Content-Type: application/http");
            Line("Content-Transfer-Encoding: binary");
            Line(string.Create(CultureInfo.InvariantCulture, $"Content-ID: {i + 1}"));
            Line();
            Line($"{operation.Method} {new Uri(baseAddress, operation.Path).AbsoluteUri} HTTP/1.1");
            if (operation.Method == HttpMethod.Patch)
            {
                // without it, a PATCH creates the record when it does not exist
                Line("If-Match: *");
            }

            if (operation.Solution is { } solution)
            {
                Line($"MSCRM.SolutionUniqueName: {solution}");
            }

            Line("Content-Type: application/json");
            Line();
            Line(operation.Body is null ? string.Empty : JsonSerializer.Serialize(operation.Body, JsonOptions));
        }

        Line($"--{changeSet}--");
        Line($"--{batch}--");

        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text.ToString()));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/mixed; boundary={batch}");
        return content;

        // the batch format requires CRLF
        void Line(string value = "") => text.Append(value).Append("\r\n");
    }

    /// <summary>Finds the JSON error and the failed operation in the multipart answer of a failed batch.</summary>
    /// <param name="body">The body of the answer.</param>
    /// <returns>The JSON, or the whole body when it holds none, and the 1-based position of the failed operation if known.</returns>
    internal static (string Error, int? Position) ReadError(string body)
    {
        var start = body.IndexOf('{', StringComparison.Ordinal);
        var end = body.LastIndexOf('}');
        var id = ContentId().Match(body);
        return (
            start >= 0 && end > start ? body[start..(end + 1)] : body,
            id.Success ? int.Parse(id.Groups[1].Value, CultureInfo.InvariantCulture) : null);
    }

    [GeneratedRegex(@"^Content-ID: (\d{1,4})\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ContentId();
}
