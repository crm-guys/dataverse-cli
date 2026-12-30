using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Columns;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Schema;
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

    /// <summary>Gets further properties of the JSON error object, such as the admin consent URL of a missing approval.</summary>
    internal IReadOnlyDictionary<string, object?> Details { get; init; } = new Dictionary<string, object?>();

    /// <summary>Gets a value indicating whether the failure is a defect in dv rather than an expected error.</summary>
    internal bool Unexpected => Kind == "unexpected";

    /// <summary>Classifies an exception thrown by a command.</summary>
    /// <param name="exception">The exception.</param>
    /// <returns>How to report it.</returns>
    internal static CommandFailure From(Exception exception) => exception switch
    {
        InputException => Usage(exception.Message),
        ConfigurationException configuration => new("configuration", configuration.Message, ExitCodes.Usage)
        {
            Details = new Dictionary<string, object?> { ["variables"] = configuration.Variables },
        },
        ProfileException => new("profile", exception.Message, ExitCodes.Failure),
        ReadOnlyProfileException readOnly => new(
            "readOnlyProfile",
            $"{readOnly.Message} To allow changes, run: dv profile set --read-only false --profile {readOnly.ProfileName}",
            ExitCodes.Failure)
        {
            Details = new Dictionary<string, object?> { ["profile"] = readOnly.ProfileName, ["environment"] = readOnly.Environment },
        },
        SchemaConflictException => new("conflict", exception.Message, ExitCodes.Failure),
        UnpublishedChangesException unpublished => new(
            "unpublishedChanges",
            $"{unpublished.Message} Check with whoever made them, or pass --overwrite-draft to replace them.",
            ExitCodes.Failure)
        {
            Details = new Dictionary<string, object?>
            {
                ["table"] = unpublished.Table,
                ["id"] = unpublished.Draft?.Id,
                ["name"] = unpublished.Draft?.Name,
                ["columns"] = unpublished.Draft?.Changed,
                ["drafts"] = unpublished.Drafts.Select(d => new { d.Id, d.Name, columns = d.Changed }),
            },
        },
        LabelsNotAppliedException notApplied => new("notApplied", notApplied.Message, ExitCodes.Failure)
        {
            Details = new Dictionary<string, object?>
            {
                ["table"] = notApplied.Table,
                ["column"] = notApplied.Column,
                ["labels"] = notApplied.Labels,
                ["isRenameable"] = notApplied.IsRenameable,
                ["isLogical"] = notApplied.IsLogical,
            },
        },
        DataverseException dataverse => new("dataverse", dataverse.Message, ExitCodes.Failure)
        {
            Status = (int?)dataverse.StatusCode,
            Code = dataverse.ErrorCode,
        },
        AuthenticationException authentication => Authentication(authentication),
        _ => new("unexpected", $"{exception.GetType().Name}: {exception.Message}", ExitCodes.Failure),
    };

    /// <summary>Creates the report of an invalid command line or input value.</summary>
    /// <param name="message">What is wrong.</param>
    /// <returns>The report.</returns>
    internal static CommandFailure Usage(string message) => new("usage", message, ExitCodes.Usage);

    /// <summary>Gets the command that signs a profile in with the Dataverse SDK sample's app.</summary>
    /// <param name="profileName">The profile, or <see langword="null"/> for the profile selected as usual.</param>
    /// <returns>The command line.</returns>
    internal static string SdkSampleLoginCommand(string? profileName) =>
        $"{LoginCommand(profileName)} --client-id {ClientIds.SdkSampleAlias}";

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
            var document = new Dictionary<string, object?> { ["kind"] = Kind, ["message"] = Message, ["status"] = Status, ["code"] = Code };
            foreach (var (name, value) in Details)
            {
                document[name] = value;
            }

            CliJson.Write(output, new { error = document });
        }
    }

    private static string LoginCommand(string? profileName) =>
        profileName is null ? "dv auth login" : $"dv auth login --profile {profileName}";

    private static CommandFailure Authentication(AuthenticationException exception)
    {
        var details = new Dictionary<string, object?>();
        if (exception.EntraErrorCode is { } entraCode)
        {
            details["entraErrorCode"] = entraCode;
        }

        switch (exception.Reason)
        {
            case AuthenticationFailure.ApprovalRequired when exception.Approval is { } approval:
                var login = approval.SdkSampleIsAlternative ? SdkSampleLoginCommand(exception.ProfileName) : null;
                details["tenantId"] = approval.TenantId;
                details["clientId"] = approval.ClientId;
                details["adminConsentUrl"] = approval.AdminConsentUrl;
                details["loginCommand"] = login;
                var message = $"{exception.Message}\n"
                    + $"An admin of the tenant can approve the app once for every user:\n  {approval.AdminConsentUrl}";
                if (login is not null)
                {
                    message += $"\nOr sign in with the app of Microsoft's Dataverse SDK sample instead:\n  {login}";
                }

                return new("approvalRequired", message, ExitCodes.Failure) { Details = details };
            case AuthenticationFailure.SignInCancelled:
                return new("signInCancelled", exception.Message, ExitCodes.Failure) { Details = details };
            case AuthenticationFailure.SignInRequired:
                return new("signInRequired", $"{exception.Message} Sign in with: {LoginCommand(exception.ProfileName)}", ExitCodes.Failure)
                {
                    Details = details,
                };
            case AuthenticationFailure.TokenCacheUnavailable:
                return new(
                    "tokenCacheUnavailable",
                    $"{exception.Message} Make a keyring available (libsecret), or keep tokens unencrypted with: "
                        + $"{LoginCommand(exception.ProfileName)} --allow-unencrypted-token-cache",
                    ExitCodes.Failure)
                {
                    Details = details,
                };
            case AuthenticationFailure.ManagedDeviceRequired:
                var brokerLogin = $"{LoginCommand(exception.ProfileName)} --mode broker";
                details["loginCommand"] = brokerLogin;
                return new(
                    "managedDeviceRequired",
                    $"{exception.Message}\nOn Windows, sign in through the Windows sign-in broker, which shows Entra the device:\n  {brokerLogin}",
                    ExitCodes.Failure)
                {
                    Details = details,
                };
            case AuthenticationFailure.TenantNotFound:
                return new("authentication", $"{exception.Message} Pass the tenant with --tenant <tenant-id>.", ExitCodes.Failure) { Details = details };
            default:
                return new("authentication", exception.Message, ExitCodes.Failure) { Details = details };
        }
    }
}
