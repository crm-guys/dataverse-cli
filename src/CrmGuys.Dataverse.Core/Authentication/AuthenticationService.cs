using Azure.Core;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// Signs profiles in and out, reports whether a run can sign in, and creates the credential a run
/// connects with. Interactive sign-in keeps tokens in one persistent cache per profile; client
/// secret sign-in keeps them in memory and reads the secret from <c>DV_CLIENT_SECRET</c> only.
/// </summary>
public sealed class AuthenticationService
{
    private readonly ProfileStore _store;
    private readonly IIdentityPlatform _platform;
    private readonly TenantDiscovery _discovery;
    private readonly EnvironmentVariables _variables;

    /// <summary>Creates the service.</summary>
    /// <param name="store">The profiles that record how they sign in.</param>
    /// <param name="platform">Signs in and issues tokens.</param>
    /// <param name="discovery">Finds the tenant of an environment.</param>
    /// <param name="variables">The environment variables of the run, for the client secret.</param>
    public AuthenticationService(ProfileStore store, IIdentityPlatform platform, TenantDiscovery discovery, EnvironmentVariables variables)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(variables);
        _store = store;
        _platform = platform;
        _discovery = discovery;
        _variables = variables;
    }

    /// <summary>Gets the persistent token cache of a profile.</summary>
    /// <param name="profileName">The profile name.</param>
    /// <param name="allowUnencrypted">Whether the cache may be stored unencrypted where the platform offers no encryption.</param>
    /// <returns>The cache.</returns>
    public static TokenCacheOptions CacheFor(string profileName, bool allowUnencrypted)
    {
        ProfileName.Validate(profileName);

        // profile names compare without case; one cache per name on every platform
        return new TokenCacheOptions($"dv-{profileName.ToLowerInvariant()}", allowUnencrypted);
    }

    /// <summary>
    /// Signs a person in through the system browser and records the app, tenant and account in the
    /// profile. Replaces the profile's earlier sign-in.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="login">The app, the tenant and the cache opt-in.</param>
    /// <param name="notice">Writes a message for people before the browser opens.</param>
    /// <param name="cancellationToken">Cancels waiting for the browser.</param>
    /// <returns>The updated profile.</returns>
    /// <exception cref="AuthenticationException">Signing in failed.</exception>
    /// <exception cref="ProfileException">The profile cannot be updated.</exception>
    public async Task<Profile> LoginInteractiveAsync(Profile profile, InteractiveLogin login, Action<string> notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(notice);
        var tenantId = login.TenantId ?? await _discovery.DiscoverAsync(profile.Environment, cancellationToken).ConfigureAwait(false);
        var request = new InteractiveSignIn(
            new CachedApp(login.ClientId, tenantId, CacheFor(profile.Name, login.AllowUnencryptedTokenCache)),
            [profile.Environment.DefaultScope])
        {
            Replaces = CachedAppOf(profile),
        };

        var app = ClientIds.AliasOf(login.ClientId) is { } alias ? $"{login.ClientId} ({alias})" : login.ClientId.ToString();
        notice($"Opening the browser to sign in to {profile.Environment} (tenant {tenantId}, app {app})...");
        SignedInAccount account;
        try
        {
            account = await _platform.SignInInteractiveAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (AuthFailures.Translate(ex, login.ClientId, tenantId, profile.Name) is { } translated)
        {
            throw translated;
        }

        var updated = profile with
        {
            Auth = new ProfileAuth(AuthMode.Interactive, login.ClientId, tenantId)
            {
                Account = new ProfileAccount(account.Username, account.HomeAccountId),
                AllowUnencryptedTokenCache = login.AllowUnencryptedTokenCache,
            },
        };
        _store.Update(updated);
        return updated;
    }

    /// <summary>
    /// Checks that an app gets a token with the secret in <c>DV_CLIENT_SECRET</c>, then records the
    /// app and tenant in the profile. The secret is never stored.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="login">The app and the tenant.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The updated profile.</returns>
    /// <exception cref="ConfigurationException"><c>DV_CLIENT_SECRET</c> is not set.</exception>
    /// <exception cref="AuthenticationException">Getting a token failed.</exception>
    /// <exception cref="ProfileException">The profile cannot be updated.</exception>
    public async Task<Profile> LoginClientSecretAsync(Profile profile, ClientSecretLogin login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(login);
        var secret = RequireSecret();
        var tenantId = login.TenantId ?? await _discovery.DiscoverAsync(profile.Environment, cancellationToken).ConfigureAwait(false);
        var credential = Credential(new ClientSecretApp(login.ClientId, tenantId, secret), profile.Name);
        await credential.GetTokenAsync(new TokenRequestContext([profile.Environment.DefaultScope]), cancellationToken).ConfigureAwait(false);

        await ForgetAsync(profile, cancellationToken).ConfigureAwait(false);
        var updated = profile with { Auth = new ProfileAuth(AuthMode.ClientSecret, login.ClientId, tenantId) };
        _store.Update(updated);
        return updated;
    }

    /// <summary>
    /// Signs a profile out: removes its tokens and forgets the account. The app and tenant stay
    /// in the profile, so the next login can use them again.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The updated profile, and whether an account was signed in.</returns>
    /// <exception cref="ProfileException">The profile cannot be updated.</exception>
    public async Task<(Profile Profile, bool WasSignedIn)> LogoutAsync(Profile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await ForgetAsync(profile, cancellationToken).ConfigureAwait(false);
        if (profile.Auth is not { Account: not null } auth)
        {
            return (profile, false);
        }

        var updated = profile with { Auth = auth with { Account = null } };
        _store.Update(updated);
        return (updated, true);
    }

    /// <summary>
    /// Removes the tokens of a profile's interactive sign-in from its cache, for example when it
    /// signs out or switches apps. The cache and the profile stay.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the tokens are removed.</returns>
    public Task ForgetAsync(Profile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return CachedAppOf(profile) is { } app ? _platform.SignOutAsync(app, cancellationToken) : Task.CompletedTask;
    }

    /// <summary>
    /// Deletes a profile's token cache with everything in it, for example when the profile is
    /// deleted. Works whatever the profile's sign-in mode, because a profile that signed in
    /// interactively before may have left a cache behind. The profile itself is not changed.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the cache is deleted.</returns>
    public Task DeleteTokenCacheAsync(Profile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _platform.DeleteCacheAsync(CacheFor(profile.Name, profile.Auth?.AllowUnencryptedTokenCache ?? false), cancellationToken);
    }

    /// <summary>Checks whether a run can get a token, without opening the browser.</summary>
    /// <param name="target">The target of the run.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The status.</returns>
    /// <exception cref="ConfigurationException">A client secret run has no <c>DV_CLIENT_SECRET</c>.</exception>
    public async Task<AuthStatus> GetStatusAsync(ConnectionTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        try
        {
            var credential = CreateCredential(target);
            await credential.GetTokenAsync(new TokenRequestContext([target.Environment.DefaultScope]), cancellationToken).ConfigureAwait(false);
            return new AuthStatus(target.Auth, SignedIn: true, Problem: null, ProblemMessage: null);
        }
        catch (AuthenticationException ex)
        {
            return new AuthStatus(target.Auth, SignedIn: false, ex.Reason, ex.Message);
        }
    }

    /// <summary>Creates the credential a run connects with. It never opens the browser.</summary>
    /// <param name="target">The target of the run.</param>
    /// <returns>The credential; its errors are <see cref="AuthenticationException"/>.</returns>
    /// <exception cref="AuthenticationException">The profile has not signed in, or has signed out.</exception>
    /// <exception cref="ConfigurationException">A client secret run has no <c>DV_CLIENT_SECRET</c>.</exception>
    public TokenCredential CreateCredential(ConnectionTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var auth = target.Auth ?? throw SignInRequired(target.ProfileName, "has not signed in");
        switch (auth.Mode)
        {
            case AuthMode.Interactive:
                var profileName = target.ProfileName ?? throw new InvalidOperationException("Interactive sign-in needs a profile.");
                var account = auth.Account ?? throw SignInRequired(profileName, "is signed out");
                var session = new InteractiveSession(
                    new CachedApp(auth.ClientId, auth.TenantId, CacheFor(profileName, auth.AllowUnencryptedTokenCache)),
                    account.HomeAccountId);
                return new PlatformCredential(
                    (scopes, cancellationToken) => _platform.AcquireTokenSilentAsync(session, scopes, cancellationToken),
                    auth.ClientId,
                    auth.TenantId,
                    profileName);
            case AuthMode.ClientSecret:
                return Credential(new ClientSecretApp(auth.ClientId, auth.TenantId, RequireSecret()), target.ProfileName);
            default:
                throw new ArgumentOutOfRangeException(nameof(target), auth.Mode, "Unknown sign-in mode.");
        }
    }

    private static CachedApp? CachedAppOf(Profile profile) =>
        profile.Auth is { Mode: AuthMode.Interactive } auth
            ? new CachedApp(auth.ClientId, auth.TenantId, CacheFor(profile.Name, auth.AllowUnencryptedTokenCache))
            : null;

    private static AuthenticationException SignInRequired(string? profileName, string state) =>
        new(AuthenticationFailure.SignInRequired, $"Profile '{profileName}' {state}.") { ProfileName = profileName };

    private PlatformCredential Credential(ClientSecretApp app, string? profileName) =>
        new((scopes, cancellationToken) => _platform.AcquireTokenForClientAsync(app, scopes, cancellationToken), app.ClientId, app.TenantId, profileName);

    private string RequireSecret() =>
        _variables.Get(EnvironmentVariables.ClientSecret) ?? throw new ConfigurationException(
            $"Client secret sign-in reads the secret from {EnvironmentVariables.ClientSecret}, which is not set. "
            + "Set it from your secret store; there is no command-line option for the secret, because command lines end up in logs and process lists.",
            [EnvironmentVariables.ClientSecret]);

    private sealed class PlatformCredential : TokenCredential
    {
        private readonly Func<IReadOnlyList<string>, CancellationToken, Task<AccessToken>> _acquire;
        private readonly Guid _clientId;
        private readonly Guid _tenantId;
        private readonly string? _profileName;

        public PlatformCredential(Func<IReadOnlyList<string>, CancellationToken, Task<AccessToken>> acquire, Guid clientId, Guid tenantId, string? profileName)
        {
            _acquire = acquire;
            _clientId = clientId;
            _tenantId = tenantId;
            _profileName = profileName;
        }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            GetTokenAsync(requestContext, cancellationToken).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            try
            {
                return await _acquire(requestContext.Scopes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (AuthFailures.Translate(ex, _clientId, _tenantId, _profileName) is { } translated)
            {
                throw translated;
            }
        }
    }
}

/// <summary>What an interactive login signs in with.</summary>
/// <param name="ClientId">The client ID of the app.</param>
/// <param name="TenantId">The tenant, or <see langword="null"/> to find the environment's tenant.</param>
/// <param name="AllowUnencryptedTokenCache">Whether tokens may be cached unencrypted where the platform offers no encryption.</param>
public sealed record InteractiveLogin(Guid ClientId, Guid? TenantId, bool AllowUnencryptedTokenCache);

/// <summary>What a client secret login signs in with; the secret comes from <c>DV_CLIENT_SECRET</c>.</summary>
/// <param name="ClientId">The client ID of the app's own registration.</param>
/// <param name="TenantId">The tenant, or <see langword="null"/> to find the environment's tenant.</param>
public sealed record ClientSecretLogin(Guid ClientId, Guid? TenantId);

/// <summary>Whether a run can get a token.</summary>
/// <param name="Auth">How the run signs in, or <see langword="null"/> before the profile's first login.</param>
/// <param name="SignedIn">Whether a token was obtained.</param>
/// <param name="Problem">Why no token was obtained, when <paramref name="SignedIn"/> is <see langword="false"/>.</param>
/// <param name="ProblemMessage">The message describing <paramref name="Problem"/>.</param>
public sealed record AuthStatus(ProfileAuth? Auth, bool SignedIn, AuthenticationFailure? Problem, string? ProblemMessage);
