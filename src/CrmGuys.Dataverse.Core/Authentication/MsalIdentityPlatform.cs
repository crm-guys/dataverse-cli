using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Azure.Core;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// The identity platform through MSAL: the system browser with a loopback redirect to
/// <c>http://localhost</c>, and MSAL's persistent cache, encrypted with DPAPI on Windows, the
/// keychain on macOS and the keyring on Linux. Unencrypted only on Linux, and only when allowed.
/// Apps that use the broker sign in through WAM on Windows, which keeps their tokens; their cache
/// keeps only the account.
/// </summary>
internal sealed class MsalIdentityPlatform : IIdentityPlatform
{
    private const string RedirectUri = "http://localhost";
    private const string KeychainService = "dv";
    private const string KeyringSchema = "dv.tokencache";

    private readonly ConcurrentDictionary<CachedApp, Lazy<Task<IPublicClientApplication>>> _publicApps = new();
    private readonly ConditionalWeakTable<ClientSecretApp, IConfidentialClientApplication> _confidentialApps = [];
    private readonly ConditionalWeakTable<FederatedApp, IConfidentialClientApplication> _federatedApps = [];

    /// <inheritdoc/>
    public bool SupportsBroker => OperatingSystem.IsWindows();

    /// <inheritdoc/>
    public async Task<SignedInAccount> SignInInteractiveAsync(InteractiveSignIn request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var app = await GetPublicAppAsync(request.App).ConfigureAwait(false);
        var result = await app.AcquireTokenInteractive(request.Scopes)
            .WithPrompt(Prompt.SelectAccount)
            .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        var signedIn = result.Account.HomeAccountId.Identifier;

        // removing a broker account would sign it out of the app in Windows, for other profiles too
        if (!request.App.UsesBroker)
        {
            foreach (var other in await app.GetAccountsAsync().ConfigureAwait(false))
            {
                if (other.HomeAccountId.Identifier != signedIn)
                {
                    await app.RemoveAsync(other).ConfigureAwait(false);
                }
            }
        }

        return new SignedInAccount(result.Account.Username, signedIn);
    }

    /// <inheritdoc/>
    public async Task<AccessToken> AcquireTokenSilentAsync(InteractiveSession session, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var app = await GetPublicAppAsync(session.App).ConfigureAwait(false);
        var account = await app.GetAccountAsync(session.HomeAccountId).ConfigureAwait(false)
            ?? throw new MsalUiRequiredException(MsalError.UserNullError, "The account is not in the token cache.");
        var result = await app.AcquireTokenSilent(scopes, account).ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return new AccessToken(result.AccessToken, result.ExpiresOn);
    }

    /// <inheritdoc/>
    public async Task<AccessToken> AcquireTokenForClientAsync(ClientSecretApp app, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var client = _confidentialApps.GetValue(app, a => ConfidentialClientApplicationBuilder.Create(a.ClientId.ToString())
            .WithClientSecret(a.Secret)
            .WithAuthority(AzureCloudInstance.AzurePublic, a.TenantId)
            .Build());
        var result = await client.AcquireTokenForClient(scopes).ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return new AccessToken(result.AccessToken, result.ExpiresOn);
    }

    /// <inheritdoc/>
    public async Task<AccessToken> AcquireTokenForFederatedAppAsync(FederatedApp app, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var client = _federatedApps.GetValue(app, a => ConfidentialClientApplicationBuilder.Create(a.ClientId.ToString())
            .WithClientAssertion(a.RequestAssertion)
            .WithAuthority(AzureCloudInstance.AzurePublic, a.TenantId)
            .Build());
        var result = await client.AcquireTokenForClient(scopes).ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return new AccessToken(result.AccessToken, result.ExpiresOn);
    }

    /// <inheritdoc/>
    public async Task SignOutAsync(CachedApp app, string? homeAccountId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        IPublicClientApplication client;
        try
        {
            client = await GetPublicAppAsync(app).ConfigureAwait(false);
        }
        catch (MsalCachePersistenceException)
        {
            // a store that cannot be opened here cannot hold tokens written here
            return;
        }

        IEnumerable<IAccount> accounts;
        if (homeAccountId is null)
        {
            accounts = await client.GetAccountsAsync().ConfigureAwait(false);
        }
        else
        {
            accounts = await client.GetAccountAsync(homeAccountId).ConfigureAwait(false) is { } account ? [account] : [];
        }

        foreach (var account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await client.RemoveAsync(account).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public Task DeleteCacheAsync(TokenCacheOptions cache, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var app in _publicApps.Keys.Where(a => a.Cache.Name == cache.Name))
        {
            _publicApps.TryRemove(app, out _);
        }

        try
        {
            var storage = Storage.Create(EncryptedStorage(cache.Name));
            storage.VerifyPersistence();
            storage.Clear(ignoreExceptions: false);
        }
        catch (MsalCachePersistenceException)
        {
            // a store that cannot be opened here cannot hold tokens written here
        }

        var unencrypted = Path.Combine(CacheDirectory, UnencryptedFile(cache.Name));
        if (File.Exists(unencrypted))
        {
            File.Delete(unencrypted);
        }

        return Task.CompletedTask;
    }

    private static string CacheDirectory => Path.Combine(MsalCacheHelper.UserRootDirectory, ".IdentityService");

    private static string UnencryptedFile(string name) => name + ".unencrypted.cache";

    private static StorageCreationProperties EncryptedStorage(string name) =>
        new StorageCreationPropertiesBuilder(name + ".cache", CacheDirectory)
            .WithMacKeyChain(KeychainService, name)
            .WithLinuxKeyring(
                KeyringSchema,
                MsalCacheHelper.LinuxKeyRingDefaultCollection,
                $"dv token cache ({name})",
                new KeyValuePair<string, string>("tool", "dv"),
                new KeyValuePair<string, string>("cache", name))
            .Build();

    private static async Task<MsalCacheHelper> CreateCacheHelperAsync(TokenCacheOptions cache)
    {
        var helper = await MsalCacheHelper.CreateAsync(EncryptedStorage(cache.Name)).ConfigureAwait(false);
        try
        {
            helper.VerifyPersistence();
            return helper;
        }
        catch (MsalCachePersistenceException) when (cache.AllowUnencrypted && OperatingSystem.IsLinux())
        {
            var unencrypted = new StorageCreationPropertiesBuilder(UnencryptedFile(cache.Name), CacheDirectory)
                .WithUnprotectedFile()
                .Build();
            return await MsalCacheHelper.CreateAsync(unencrypted).ConfigureAwait(false);
        }
    }

    private static async Task<IPublicClientApplication> CreatePublicAppAsync(CachedApp app)
    {
        var helper = await CreateCacheHelperAsync(app.Cache).ConfigureAwait(false);
        var builder = PublicClientApplicationBuilder.Create(app.ClientId.ToString())
            .WithAuthority(AzureCloudInstance.AzurePublic, app.TenantId);

        // the broker lists no accounts, so a later run finds the profile's account only in the cache
        var client = app.UsesBroker
            ? builder.WithDefaultRedirectUri()
                .WithParentActivityOrWindow(ConsoleWindow.Handle)
                .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows) { Title = "dv" })
                .Build()
            : builder.WithRedirectUri(RedirectUri).Build();
        helper.RegisterCache(client.UserTokenCache);
        return client;
    }

    private async Task<IPublicClientApplication> GetPublicAppAsync(CachedApp app)
    {
        var lazy = _publicApps.GetOrAdd(app, key => new Lazy<Task<IPublicClientApplication>>(() => CreatePublicAppAsync(key)));
        try
        {
            return await lazy.Value.ConfigureAwait(false);
        }
        catch
        {
            _publicApps.TryRemove(new KeyValuePair<CachedApp, Lazy<Task<IPublicClientApplication>>>(app, lazy));
            throw;
        }
    }
}
