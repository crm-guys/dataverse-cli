using Azure.Core;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// Signs profiles in and out, reports whether a run can sign in, and creates the credential a run
/// connects with. Sign-in through the browser keeps tokens in one persistent cache per profile;
/// sign-in through the Windows sign-in broker keeps only the account in a second one and leaves the
/// tokens to Windows. Client secret sign-in keeps tokens in memory and reads the secret from
/// <c>DV_CLIENT_SECRET</c> only. Sign-in with an Azure DevOps service connection keeps tokens in
/// memory as well.
/// </summary>
public sealed class AuthenticationService
{
    private readonly ProfileStore _store;
    private readonly IIdentityPlatform _platform;
    private readonly TenantDiscovery _discovery;
    private readonly ServiceConnectionTokens _serviceConnectionTokens;
    private readonly EnvironmentVariables _variables;

    /// <summary>Creates the service.</summary>
    /// <param name="store">The profiles that record how they sign in.</param>
    /// <param name="platform">Signs in and issues tokens.</param>
    /// <param name="discovery">Finds the tenant of an environment.</param>
    /// <param name="serviceConnectionTokens">Requests tokens from Azure DevOps.</param>
    /// <param name="variables">The environment variables of the run, for the client secret or the service connection.</param>
    public AuthenticationService(
        ProfileStore store,
        IIdentityPlatform platform,
        TenantDiscovery discovery,
        ServiceConnectionTokens serviceConnectionTokens,
        EnvironmentVariables variables)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(serviceConnectionTokens);
        ArgumentNullException.ThrowIfNull(variables);
        _store = store;
        _platform = platform;
        _discovery = discovery;
        _serviceConnectionTokens = serviceConnectionTokens;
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
    /// Gets the persistent cache of a profile's sign-in through the Windows sign-in broker, apart
    /// from <see cref="CacheFor"/>: removing the accounts of a browser sign-in must leave the
    /// broker's account of the same app in place.
    /// </summary>
    /// <param name="profileName">The profile name.</param>
    /// <returns>The cache.</returns>
    public static TokenCacheOptions BrokerCacheFor(string profileName)
    {
        ProfileName.Validate(profileName);

        // profile names have no dot, so no profile's own cache can take this name
        return new TokenCacheOptions($"dv-{profileName.ToLowerInvariant()}.broker", AllowUnencrypted: false);
    }

    /// <summary>
    /// Signs a person in through the system browser, or the Windows sign-in broker, and records the
    /// app, tenant and account in the profile. Replaces the profile's earlier sign-in.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="login">The app, the tenant, the broker and the cache opt-in.</param>
    /// <param name="notice">Writes a message for people before the browser or the broker opens.</param>
    /// <param name="cancellationToken">Cancels waiting for the sign-in.</param>
    /// <returns>The updated profile.</returns>
    /// <exception cref="InputException">The login asks for the broker on a machine that has none.</exception>
    /// <exception cref="AuthenticationException">Signing in failed.</exception>
    /// <exception cref="ProfileException">The profile cannot be updated.</exception>
    public async Task<Profile> LoginInteractiveAsync(Profile profile, InteractiveLogin login, Action<string> notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(notice);
        if (login.UsesBroker && !_platform.SupportsBroker)
        {
            throw new InputException("Broker sign-in needs the Windows sign-in broker, which this machine does not have: it works on Windows only.");
        }

        var tenantId = login.TenantId ?? await _discovery.DiscoverAsync(profile.Environment, cancellationToken).ConfigureAwait(false);
        var app = login.UsesBroker
            ? new CachedApp(login.ClientId, tenantId, BrokerCacheFor(profile.Name)) { UsesBroker = true }
            : new CachedApp(login.ClientId, tenantId, CacheFor(profile.Name, login.AllowUnencryptedTokenCache));
        var request = new InteractiveSignIn(app, [profile.Environment.DefaultScope]);

        var appName = ClientIds.AliasOf(login.ClientId) is { } alias ? $"{login.ClientId} ({alias})" : login.ClientId.ToString();
        notice(login.UsesBroker
            ? $"Opening the Windows sign-in for {profile.Environment} (tenant {tenantId}, app {appName})..."
            : $"Opening the browser to sign in to {profile.Environment} (tenant {tenantId}, app {appName})...");
        SignedInAccount account;
        try
        {
            account = await _platform.SignInInteractiveAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (AuthFailures.Translate(ex, login.ClientId, tenantId, profile.Name, login.UsesBroker) is { } translated)
        {
            throw translated;
        }

        if (LeavesBehind(profile.Auth, app, account))
        {
            await ForgetAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        var updated = profile with
        {
            Auth = new ProfileAuth(login.UsesBroker ? AuthMode.Broker : AuthMode.Interactive, login.ClientId, tenantId)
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
    /// Removes the tokens of a profile's sign-in through the browser from its cache, or signs its
    /// account out of the app in the Windows sign-in broker, for example when it signs out or
    /// switches apps. The cache, the person's Windows sign-in and the profile stay.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the tokens are removed.</returns>
    public Task ForgetAsync(Profile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Auth switch
        {
            { Mode: AuthMode.Interactive } auth => _platform.SignOutAsync(CachedAppOf(profile.Name, auth), null, cancellationToken),

            // the broker's other accounts of the app may belong to other profiles
            { Mode: AuthMode.Broker, Account: { } account } auth =>
                _platform.SignOutAsync(CachedAppOf(profile.Name, auth), account.HomeAccountId, cancellationToken),
            _ => Task.CompletedTask,
        };
    }

    /// <summary>
    /// Deletes a profile's token caches with everything in them, and signs a broker account out, for
    /// example when the profile is deleted. Works whatever the profile's sign-in mode, because a
    /// profile that signed in another way before may have left a cache behind. The profile itself
    /// is not changed.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the cache is deleted.</returns>
    public async Task DeleteTokenCacheAsync(Profile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Auth is { Mode: AuthMode.Broker })
        {
            await ForgetAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        await _platform.DeleteCacheAsync(CacheFor(profile.Name, profile.Auth?.AllowUnencryptedTokenCache ?? false), cancellationToken).ConfigureAwait(false);
        await _platform.DeleteCacheAsync(BrokerCacheFor(profile.Name), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks whether a run can get a token, without opening the browser.</summary>
    /// <param name="target">The target of the run.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>The status.</returns>
    /// <exception cref="ConfigurationException">The variables of a client secret or service connection run are missing or invalid.</exception>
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
    /// <exception cref="ConfigurationException">The variables of a client secret or service connection run are missing or invalid.</exception>
    public TokenCredential CreateCredential(ConnectionTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var auth = target.Auth ?? throw SignInRequired(target.ProfileName, "has not signed in");
        switch (auth.Mode)
        {
            case AuthMode.Interactive or AuthMode.Broker:
                var profileName = target.ProfileName ?? throw new InvalidOperationException("Interactive sign-in needs a profile.");
                var account = auth.Account ?? throw SignInRequired(profileName, "is signed out");
                var session = new InteractiveSession(CachedAppOf(profileName, auth), account.HomeAccountId);
                return new PlatformCredential(
                    (scopes, cancellationToken) => _platform.AcquireTokenSilentAsync(session, scopes, cancellationToken),
                    auth.ClientId,
                    auth.TenantId,
                    profileName,
                    session.App.UsesBroker);
            case AuthMode.ClientSecret:
                return Credential(new ClientSecretApp(auth.ClientId, auth.TenantId, RequireSecret()), target.ProfileName);
            case AuthMode.ServiceConnection:
                var connection = ServiceConnection.FromVariables(_variables);
                var app = new FederatedApp(auth.ClientId, auth.TenantId, ct => _serviceConnectionTokens.RequestAsync(connection, ct));
                return new PlatformCredential(
                    (scopes, cancellationToken) => _platform.AcquireTokenForFederatedAppAsync(app, scopes, cancellationToken),
                    auth.ClientId,
                    auth.TenantId,
                    target.ProfileName,
                    broker: false);
            default:
                throw new ArgumentOutOfRangeException(nameof(target), auth.Mode, "Unknown sign-in mode.");
        }
    }

    private static CachedApp CachedAppOf(string profileName, ProfileAuth auth) => auth.Mode == AuthMode.Broker
        ? new(auth.ClientId, auth.TenantId, BrokerCacheFor(profileName)) { UsesBroker = true }
        : new(auth.ClientId, auth.TenantId, CacheFor(profileName, auth.AllowUnencryptedTokenCache));

    // Tells whether a new sign-in leaves the profile's earlier one behind, whose tokens must go.
    // A browser sign-in with the same app has already removed the other accounts from the profile's cache.
    private static bool LeavesBehind(ProfileAuth? earlier, CachedApp app, SignedInAccount account) => earlier switch
    {
        { Mode: AuthMode.Interactive } => app.UsesBroker || earlier.ClientId != app.ClientId,
        { Mode: AuthMode.Broker } => !app.UsesBroker || earlier.ClientId != app.ClientId || earlier.Account?.HomeAccountId != account.HomeAccountId,
        _ => false,
    };

    private static AuthenticationException SignInRequired(string? profileName, string state) =>
        new(AuthenticationFailure.SignInRequired, $"Profile '{profileName}' {state}.") { ProfileName = profileName };

    private PlatformCredential Credential(ClientSecretApp app, string? profileName) =>
        new((scopes, cancellationToken) => _platform.AcquireTokenForClientAsync(app, scopes, cancellationToken), app.ClientId, app.TenantId, profileName, broker: false);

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
        private readonly bool _broker;

        public PlatformCredential(Func<IReadOnlyList<string>, CancellationToken, Task<AccessToken>> acquire, Guid clientId, Guid tenantId, string? profileName, bool broker)
        {
            _acquire = acquire;
            _clientId = clientId;
            _tenantId = tenantId;
            _profileName = profileName;
            _broker = broker;
        }

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            GetTokenAsync(requestContext, cancellationToken).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
        {
            try
            {
                return await _acquire(requestContext.Scopes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (AuthFailures.Translate(ex, _clientId, _tenantId, _profileName, _broker) is { } translated)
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
public sealed record InteractiveLogin(Guid ClientId, Guid? TenantId, bool AllowUnencryptedTokenCache)
{
    /// <summary>Gets a value indicating whether the person signs in through the Windows sign-in broker instead of the browser.</summary>
    public bool UsesBroker { get; init; }
}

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
