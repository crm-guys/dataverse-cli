using System.Text.RegularExpressions;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>Translates the exceptions of MSAL into <see cref="AuthenticationException"/>.</summary>
internal static partial class AuthFailures
{
    // consent missing (65001), declined on the "need admin approval" page (65004), admin consent
    // required (90094), admin consent workflow request (90095), admin consent required for a risky app (900941)
    private static readonly HashSet<string> ApprovalCodes = ["AADSTS65001", "AADSTS65004", "AADSTS90094", "AADSTS90095", "AADSTS900941"];

    // Conditional Access requires a compliant device (53000) or a domain-joined device (53001)
    private static readonly HashSet<string> ManagedDeviceCodes = ["AADSTS53000", "AADSTS53001"];

    // no federated credential matches the token (70021), its issuer (700211), audience (700212) or subject (700213)
    private static readonly HashSet<string> FederatedCredentialCodes = ["AADSTS70021", "AADSTS700211", "AADSTS700212", "AADSTS700213"];

    // the redirect URI does not match the app registration's
    private const string RedirectUriMismatch = "AADSTS50011";

    /// <summary>Translates an exception thrown while signing in or getting a token.</summary>
    /// <param name="exception">The exception.</param>
    /// <param name="clientId">The app that was signing in.</param>
    /// <param name="tenantId">The tenant it was signing in to.</param>
    /// <param name="profileName">The profile that was signing in, or <see langword="null"/> for a run without a profile.</param>
    /// <param name="broker">Whether it was signing in through the Windows sign-in broker.</param>
    /// <returns>The translated exception, or <see langword="null"/> when <paramref name="exception"/> does not come from signing in.</returns>
    internal static AuthenticationException? Translate(Exception exception, Guid clientId, Guid tenantId, string? profileName, bool broker)
    {
        var code = exception is MsalException ? EntraErrorCode(exception.Message) : null;
        return exception switch
        {
            AuthenticationException translated => translated,
            MsalException when !broker && code is not null && ManagedDeviceCodes.Contains(code) => new(
                AuthenticationFailure.ManagedDeviceRequired,
                $"Tenant {tenantId} requires a managed device, and the sign-in through the browser did not show Entra this device ({code}).",
                exception)
            { ProfileName = profileName, EntraErrorCode = code },
            MsalException when broker && code == RedirectUriMismatch => new(
                AuthenticationFailure.Failed,
                $"The app {clientId} is not set up for the Windows sign-in broker: its app registration needs the redirect URI "
                    + $"ms-appx-web://microsoft.aad.brokerplugin/{clientId} under 'Mobile and desktop applications' ({code}).",
                exception)
            { ProfileName = profileName, EntraErrorCode = code },
            MsalException when code is not null && FederatedCredentialCodes.Contains(code) => new(
                AuthenticationFailure.Failed,
                $"Entra did not accept the token of the service connection: the app {clientId} in tenant {tenantId} has no matching federated credential. "
                    + $"Check that {EnvironmentVariables.ClientId} is the app registration of the service connection. {FirstLine(exception.Message)}",
                exception)
            { ProfileName = profileName, EntraErrorCode = code },
            MsalCachePersistenceException => new(
                AuthenticationFailure.TokenCacheUnavailable,
                $"Tokens cannot be cached encrypted on this machine: {FirstLine(exception.Message)}",
                exception)
            { ProfileName = profileName },
            MsalUiRequiredException => new(
                AuthenticationFailure.SignInRequired,
                $"The sign-in {Of(profileName)}has expired or needs interaction{Detail(code)}.",
                exception)
            { ProfileName = profileName, EntraErrorCode = code },
            MsalClientException { ErrorCode: MsalError.AuthenticationCanceledError } => new(
                AuthenticationFailure.SignInCancelled,
                broker ? "The sign-in was cancelled in the Windows sign-in window." : "The sign-in was cancelled in the browser.",
                exception)
            { ProfileName = profileName },
            MsalException when code is not null && ApprovalCodes.Contains(code) => new(
                AuthenticationFailure.ApprovalRequired,
                $"Tenant {tenantId} has not approved the app {clientId} ({code}).",
                exception)
            { ProfileName = profileName, EntraErrorCode = code, Approval = new MissingApproval(tenantId, clientId) },
            MsalException => new(
                AuthenticationFailure.Failed,
                $"Signing in failed: {FirstLine(exception.Message)}",
                exception)
            { ProfileName = profileName, EntraErrorCode = code },
            _ => null,
        };
    }

    /// <summary>Finds the Entra error code in a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The first code such as <c>AADSTS65001</c>, or <see langword="null"/>.</returns>
    internal static string? EntraErrorCode(string message)
    {
        var match = Aadsts().Match(message);
        return match.Success ? match.Value : null;
    }

    private static string Of(string? profileName) => profileName is null ? string.Empty : $"of profile '{profileName}' ";

    private static string Detail(string? code) => code is null ? string.Empty : $" ({code})";

    private static string FirstLine(string message)
    {
        var line = message.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        return (end < 0 ? line : line[..end]).ToString();
    }

    [GeneratedRegex(@"AADSTS\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Aadsts();
}
