using Azure.Identity;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Cli;

/// <summary>How a failed command is reported: exit code, message and JSON error document.</summary>
/// <param name="Kind">The kind of failure, written to JSON as <c>error.kind</c>.</param>
/// <param name="Message">The message for people.</param>
/// <param name="ExitCode">The process exit code.</param>
internal sealed record CommandFailure(string Kind, string Message, int ExitCode)
{
    /// <summary>Gets the HTTP status of a failed Dataverse request, if the failure is one.</summary>
    internal int? Status { get; init; }

    /// <summary>Gets the Dataverse error code of a failed request, if the failure is one and Dataverse sent a code.</summary>
    internal string? Code { get; init; }

    /// <summary>Gets a value indicating whether the failure is a defect in dv rather than an expected error.</summary>
    internal bool Unexpected => Kind == "unexpected";

    /// <summary>Classifies an exception thrown by a command.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>How to report it.</returns>
    internal static CommandFailure From(Exception exception) => exception switch
    {
        InputException => Usage(exception.Message),
        ProfileException => new("profile", exception.Message, ExitCodes.Failure),
        DataverseException dataverse => new("dataverse", dataverse.Message, ExitCodes.Failure)
        {
            Status = (int?)dataverse.StatusCode,
            Code = dataverse.ErrorCode,
        },
        AuthenticationFailedException or CredentialUnavailableException =>
            new("authentication", $"Sign-in failed: {exception.Message}", ExitCodes.Failure),
        _ => new("unexpected", $"{exception.GetType().Name}: {exception.Message}", ExitCodes.Failure),
    };

    /// <summary>Creates the report of an invalid command line or input value.</summary>
    /// <param name="message">What is wrong.</param>
    /// <returns>The report.</returns>
    internal static CommandFailure Usage(string message) => new("usage", message, ExitCodes.Usage);

    /// <summary>Writes the failure: the message to standard error, and with <c>--json</c> the error document to standard output.</summary>
    /// <param name="output">Standard output.</param>
    /// <param name="error">Standard error.</param>
    /// <param name="json">Whether <c>--json</c> is set.</param>
    /// <param name="details">Extra text for standard error, such as a stack trace.</param>
    internal void Write(TextWriter output, TextWriter error, bool json, string? details = null)
    {
        var status = Status is null ? string.Empty : Code is null ? $" (HTTP {Status})" : $" (HTTP {Status}, {Code})";
        error.WriteLine($"error: {Message}{status}");
        if (details is not null)
        {
            error.WriteLine(details);
        }

        if (json)
        {
            CliJson.Write(output, new { error = new { kind = Kind, message = Message, status = Status, code = Code } });
        }
    }
}
