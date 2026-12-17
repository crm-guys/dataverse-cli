namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>Why signing in failed.</summary>
public enum AuthenticationFailure
{
    /// <summary>Entra rejected the sign-in or the token request for a reason not listed here.</summary>
    Failed,

    /// <summary>The person cancelled the sign-in in the browser or the broker's window.</summary>
    SignInCancelled,

    /// <summary>The tenant has not approved the app; <see cref="AuthenticationException.Approval"/> says how to get past it.</summary>
    ApprovalRequired,

    /// <summary>No sign-in exists, or it has expired or needs interaction; only an interactive login helps.</summary>
    SignInRequired,

    /// <summary>Tokens cannot be cached encrypted on this machine, and unencrypted caching was not allowed.</summary>
    TokenCacheUnavailable,

    /// <summary>The tenant of the environment could not be found.</summary>
    TenantNotFound,

    /// <summary>
    /// Conditional Access requires a compliant or domain-joined device, and the sign-in through the
    /// browser did not show Entra the device; the Windows sign-in broker does.
    /// </summary>
    ManagedDeviceRequired,
}

/// <summary>Signing in or getting a token failed.</summary>
public sealed class AuthenticationException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public AuthenticationException()
        : this(AuthenticationFailure.Failed, "Signing in failed.")
    {
    }

    /// <summary>Creates the exception for an unspecified failure.</summary>
    /// <param name="message">Describes what failed.</param>
    public AuthenticationException(string message)
        : this(AuthenticationFailure.Failed, message)
    {
    }

    /// <summary>Creates the exception for an unspecified failure with the error that caused it.</summary>
    /// <param name="message">Describes what failed.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public AuthenticationException(string message, Exception innerException)
        : this(AuthenticationFailure.Failed, message, innerException)
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="reason">Why signing in failed.</param>
    /// <param name="message">Describes what failed.</param>
    /// <param name="innerException">The error that caused this one, if any.</param>
    public AuthenticationException(AuthenticationFailure reason, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Reason = reason;
    }

    /// <summary>Gets why signing in failed.</summary>
    public AuthenticationFailure Reason { get; }

    /// <summary>Gets the profile that was signing in, or <see langword="null"/> for a run without a profile.</summary>
    public string? ProfileName { get; init; }

    /// <summary>Gets the Entra error code, such as <c>AADSTS65001</c>, when Entra sent one.</summary>
    public string? EntraErrorCode { get; init; }

    /// <summary>Gets the ways past a missing approval, set when <see cref="Reason"/> is <see cref="AuthenticationFailure.ApprovalRequired"/>.</summary>
    public MissingApproval? Approval { get; init; }
}

/// <summary>A tenant that has not approved an app, and how an admin approves it.</summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="ClientId">The app that is not approved.</param>
public sealed record MissingApproval(Guid TenantId, Guid ClientId)
{
    /// <summary>Gets the URL where an admin of the tenant approves the app for every user.</summary>
    public Uri AdminConsentUrl => new($"https://login.microsoftonline.com/{TenantId}/adminconsent?client_id={ClientId}");

    /// <summary>
    /// Gets a value indicating whether signing in with the Dataverse SDK sample's app is another way
    /// past; it is not when that app is the one missing approval.
    /// </summary>
    public bool SdkSampleIsAlternative => ClientId != ClientIds.SdkSample;
}
