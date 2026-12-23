using Azure.Core;
using CrmGuys.Dataverse.Core.Authentication;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>
/// Plays the identity platform without a browser, a broker or Entra: sign-ins succeed as
/// <see cref="Account"/> unless a failure is set, and every call is recorded.
/// </summary>
public sealed class FakeIdentityPlatform : IIdentityPlatform
{
    public const string Username = "someone@contoso.com";
    public const string HomeAccountId = "33333333-3333-3333-3333-333333333333.22222222-2222-2222-2222-222222222222";

    private int _tokens;

    public bool SupportsBroker { get; set; } = true;

    /// <summary>Gets or sets the account that interactive sign-ins sign in.</summary>
    public SignedInAccount Account { get; set; } = new(Username, HomeAccountId);

    /// <summary>Gets or sets what the next interactive sign-in throws instead of succeeding.</summary>
    public Exception? SignInFailure { get; set; }

    /// <summary>Gets or sets what silent token requests throw instead of succeeding.</summary>
    public Exception? SilentFailure { get; set; }

    /// <summary>Gets or sets what client secret and federated token requests throw instead of succeeding.</summary>
    public Exception? ClientFailure { get; set; }

    public List<InteractiveSignIn> SignIns { get; } = [];

    public List<InteractiveSession> SilentRequests { get; } = [];

    public List<ClientSecretApp> ClientRequests { get; } = [];

    public List<FederatedApp> FederatedRequests { get; } = [];

    /// <summary>Gets the tokens of the other issuer that federated token requests presented.</summary>
    public List<string> Assertions { get; } = [];

    public List<SignOut> SignOuts { get; } = [];

    public List<TokenCacheOptions> DeletedCaches { get; } = [];

    public List<string> RequestedScopes { get; } = [];

    public Task<SignedInAccount> SignInInteractiveAsync(InteractiveSignIn request, CancellationToken cancellationToken)
    {
        SignIns.Add(request);
        RequestedScopes.AddRange(request.Scopes);
        return SignInFailure is { } failure
            ? Task.FromException<SignedInAccount>(failure)
            : Task.FromResult(Account);
    }

    public Task<AccessToken> AcquireTokenSilentAsync(InteractiveSession session, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        SilentRequests.Add(session);
        RequestedScopes.AddRange(scopes);
        return SilentFailure is { } failure ? Task.FromException<AccessToken>(failure) : Task.FromResult(Token());
    }

    public Task<AccessToken> AcquireTokenForClientAsync(ClientSecretApp app, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        ClientRequests.Add(app);
        RequestedScopes.AddRange(scopes);
        return ClientFailure is { } failure ? Task.FromException<AccessToken>(failure) : Task.FromResult(Token());
    }

    public async Task<AccessToken> AcquireTokenForFederatedAppAsync(FederatedApp app, IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        FederatedRequests.Add(app);
        RequestedScopes.AddRange(scopes);
        Assertions.Add(await app.RequestAssertion(cancellationToken));
        return ClientFailure is { } failure ? throw failure : Token();
    }

    public Task SignOutAsync(CachedApp app, string? homeAccountId, CancellationToken cancellationToken)
    {
        SignOuts.Add(new SignOut(app, homeAccountId));
        return Task.CompletedTask;
    }

    public Task DeleteCacheAsync(TokenCacheOptions cache, CancellationToken cancellationToken)
    {
        DeletedCaches.Add(cache);
        return Task.CompletedTask;
    }

    private AccessToken Token() => new($"token-{Interlocked.Increment(ref _tokens)}", DateTimeOffset.UtcNow.AddHours(1));
}

/// <summary>A recorded sign-out: the app, and the account or <see langword="null"/> for every account.</summary>
public sealed record SignOut(CachedApp App, string? HomeAccountId);
