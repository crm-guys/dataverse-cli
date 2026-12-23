using System.Globalization;
using System.Net;
using System.Text.Json;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// A Web API request failed: Dataverse answered with an error status, or it could not be reached.
/// </summary>
public sealed class DataverseException : Exception
{
    private const int MaxBodyInMessage = 500;

    /// <summary>Creates the exception with a default message.</summary>
    public DataverseException()
        : base("The Dataverse request failed.")
    {
    }

    /// <summary>Creates the exception without status or error code.</summary>
    /// <param name="message">Describes what failed.</param>
    public DataverseException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception for a request that got no answer.</summary>
    /// <param name="message">Describes what failed.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public DataverseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for an error answer.</summary>
    /// <param name="statusCode">The HTTP status of the answer.</param>
    /// <param name="errorCode">The Dataverse error code, such as <c>0x80040217</c>, if the answer has one.</param>
    /// <param name="message">The error message, normally the one Dataverse sent.</param>
    public DataverseException(HttpStatusCode statusCode, string? errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    /// <summary>Gets the HTTP status of the answer, or <see langword="null"/> when there was none.</summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>Gets the Dataverse error code, such as <c>0x80040217</c>, or <see langword="null"/> when there is none.</summary>
    public string? ErrorCode { get; }

    /// <summary>Creates the exception from an error answer, reading Dataverse's error code and message from its body.</summary>
    /// <param name="response">The answer, with a status that is not a success.</param>
    /// <param name="changeSet">The operations of the change set that failed, or <see langword="null"/> for a single request.</param>
    /// <param name="cancellationToken">Cancels reading the body.</param>
    /// <returns>The exception.</returns>
    internal static async Task<DataverseException> FromResponseAsync(
        HttpResponseMessage response,
        IReadOnlyList<ChangeSetOperation>? changeSet,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var prefix = string.Empty;
        if (changeSet is not null)
        {
            (body, var position) = ChangeSet.ReadError(body);
            if (position is { } failed && failed >= 1 && failed <= changeSet.Count)
            {
                prefix = $"Could not {changeSet[failed - 1].Description}: ";
            }
        }

        if (TryReadError(body, out var code, out var message))
        {
            return new DataverseException(response.StatusCode, code, prefix + message);
        }

        var status = string.Create(CultureInfo.InvariantCulture, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        var text = body.Trim();
        if (text.Length > MaxBodyInMessage)
        {
            text = string.Concat(text.AsSpan(0, MaxBodyInMessage), "…");
        }

        return new DataverseException(response.StatusCode, null, text.Length == 0 ? status : $"{status}: {text}");
    }

    private static bool TryReadError(string body, out string? code, out string message)
    {
        code = null;
        message = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("error", out var error)
                || error.ValueKind != JsonValueKind.Object
                || !error.TryGetProperty("message", out var text)
                || text.GetString() is not { Length: > 0 } value)
            {
                return false;
            }

            message = value;
            code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String && c.GetString() is { Length: > 0 } s
                ? s
                : null;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
