using Azure.Core;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>Issues numbered fake tokens and records the scopes they were requested for.</summary>
public sealed class FakeTokenCredential : TokenCredential
{
    private int _count;

    public List<string> RequestedScopes { get; } = [];

    public Exception? Failure { get; set; }

    public int TokensIssued => _count;

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        lock (RequestedScopes)
        {
            RequestedScopes.AddRange(requestContext.Scopes);
        }

        return new AccessToken($"token-{Interlocked.Increment(ref _count)}", DateTimeOffset.UtcNow.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        ValueTask.FromResult(GetToken(requestContext, cancellationToken));
}
