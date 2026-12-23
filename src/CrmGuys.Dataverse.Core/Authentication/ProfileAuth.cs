namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>How a profile signs in to its environment.</summary>
public enum AuthMode
{
    /// <summary>A person signs in through the system browser; tokens are kept in MSAL's encrypted cache.</summary>
    Interactive,

    /// <summary>An app registration signs in with a client secret from <c>DV_CLIENT_SECRET</c>; tokens stay in memory.</summary>
    ClientSecret,

    /// <summary>
    /// A person signs in through the Windows sign-in broker (WAM), which shows Entra the device;
    /// Windows keeps the tokens, MSAL's encrypted cache only the account. Windows only.
    /// </summary>
    Broker,

    /// <summary>
    /// An app registration signs in with a token of the Azure DevOps service connection in
    /// <c>DV_SERVICE_CONNECTION_ID</c>; tokens stay in memory. Only for runs without a profile.
    /// </summary>
    ServiceConnection,
}

/// <summary>
/// How a profile signs in: the mode, the app registration and the tenant, and when a person signs
/// in, their account. Never holds tokens or secrets.
/// </summary>
/// <param name="Mode">The sign-in mode.</param>
/// <param name="ClientId">The client ID of the app registration that tokens are issued to.</param>
/// <param name="TenantId">The Entra tenant of the environment.</param>
public sealed record ProfileAuth(AuthMode Mode, Guid ClientId, Guid TenantId)
{
    /// <summary>
    /// Gets the account that signed in through the browser or the broker, or <see langword="null"/>
    /// for client secret sign-in and after signing out.
    /// </summary>
    public ProfileAccount? Account { get; init; }

    /// <summary>
    /// Gets a value indicating whether tokens may be cached unencrypted where the platform offers no
    /// encryption, such as Linux without a keyring. Only ever set by an explicit opt-in.
    /// </summary>
    public bool AllowUnencryptedTokenCache { get; init; }
}

/// <summary>The account a person signed in with. Identifies the account; holds no tokens.</summary>
/// <param name="Username">The sign-in name, such as <c>someone@contoso.com</c>.</param>
/// <param name="HomeAccountId">MSAL's identifier of the account in the token cache.</param>
public sealed record ProfileAccount(string Username, string HomeAccountId);
