using Azure.Core;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// The Microsoft identity platform as dv uses it: browser sign-in, tokens from a persistent cache,
/// and tokens for an app with a client secret. Implementations throw the exceptions of MSAL
/// (<c>Microsoft.Identity.Client</c>); <see cref="AuthenticationService"/> translates them.
/// </summary>
public interface IIdentityPlatform
{
    /// <summary>
    /// Signs a person in through the system browser and keeps the tokens in the persistent cache.
    /// Checks that the cache can be persisted before the browser opens.
    /// </summary>
    /// <param name="request">The app, tenant, scopes and cache.</param>
    /// <param name="cancellationToken">Cancels waiting for the browser.</param>
    /// <returns>The account that signed in.</returns>
    Task<SignedInAccount> SignInInteractiveAsync(InteractiveSignIn request, CancellationToken cancellationToken);

    /// <summary>Gets a token for a signed-in account from the persistent cache, refreshing it without interaction when needed.</summary>
    /// <param name="session">The app, tenant, account and cache.</param>
    /// <param name="scopes">The scopes of the token.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The token.</returns>
    Task<AccessToken> AcquireTokenSilentAsync(InteractiveSession session, IReadOnlyList<string> scopes, CancellationToken cancellationToken);

    /// <summary>Gets a token for an app with its client secret. Tokens are cached in memory only.</summary>
    /// <param name="app">The app, tenant and secret.</param>
    /// <param name="scopes">The scopes of the token.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The token.</returns>
    Task<AccessToken> AcquireTokenForClientAsync(ClientSecretApp app, IReadOnlyList<string> scopes, CancellationToken cancellationToken);

    /// <summary>
    /// Removes every account of an app, with its tokens, from a persistent cache. A cache that cannot
    /// be opened on this machine holds nothing, so it is not an error.
    /// </summary>
    /// <param name="app">The app and its cache.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the accounts are removed.</returns>
    Task SignOutAsync(CachedApp app, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a persistent cache with everything in it: its encrypted store and its unencrypted
    /// file, if one was allowed. A cache that does not exist, or cannot be opened on this machine,
    /// is not an error.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the cache is deleted.</returns>
    Task DeleteCacheAsync(TokenCacheOptions cache, CancellationToken cancellationToken);
}

/// <summary>A persistent token cache.</summary>
/// <param name="Name">The cache name; one cache per profile.</param>
/// <param name="AllowUnencrypted">Whether the cache may be stored unencrypted where the platform offers no encryption.</param>
public sealed record TokenCacheOptions(string Name, bool AllowUnencrypted);

/// <summary>A public client app whose tokens are kept in a persistent cache.</summary>
/// <param name="ClientId">The client ID of the app.</param>
/// <param name="TenantId">The tenant.</param>
/// <param name="Cache">The cache that keeps the tokens.</param>
public sealed record CachedApp(Guid ClientId, Guid TenantId, TokenCacheOptions Cache);

/// <summary>What an interactive sign-in asks for.</summary>
/// <param name="App">The app, the tenant to sign in to and the cache that keeps the tokens.</param>
/// <param name="Scopes">The scopes to consent to and get a token for.</param>
public sealed record InteractiveSignIn(CachedApp App, IReadOnlyList<string> Scopes)
{
    /// <summary>
    /// Gets the app of the sign-in this one replaces. After success, the cache holds only the new
    /// account: other accounts of the same app, and every account of a different app, are removed.
    /// </summary>
    public CachedApp? Replaces { get; init; }
}

/// <summary>A signed-in account whose tokens are in a persistent cache.</summary>
/// <param name="App">The app, the tenant and the cache.</param>
/// <param name="HomeAccountId">MSAL's identifier of the account.</param>
public sealed record InteractiveSession(CachedApp App, string HomeAccountId);

/// <summary>The account an interactive sign-in signed in.</summary>
/// <param name="Username">The sign-in name.</param>
/// <param name="HomeAccountId">MSAL's identifier of the account.</param>
public sealed record SignedInAccount(string Username, string HomeAccountId);

/// <summary>An app registration that signs in with a client secret.</summary>
public sealed class ClientSecretApp
{
    /// <summary>Creates the app.</summary>
    /// <param name="clientId">The client ID.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="secret">The client secret.</param>
    public ClientSecretApp(Guid clientId, Guid tenantId, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        ClientId = clientId;
        TenantId = tenantId;
        Secret = secret;
    }

    /// <summary>Gets the client ID.</summary>
    public Guid ClientId { get; }

    /// <summary>Gets the tenant.</summary>
    public Guid TenantId { get; }

    /// <summary>Gets the client secret.</summary>
    public string Secret { get; }

    /// <summary>Describes the app without its secret.</summary>
    /// <returns>The client ID and tenant.</returns>
    public override string ToString() => $"app {ClientId} in tenant {TenantId}";
}
