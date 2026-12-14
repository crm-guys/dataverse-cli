using System.Net.Http.Headers;
using Azure.Core;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// Adds an access token for the environment to every attempt of a request, so a retry after a
/// long wait gets a fresh token from the credential.
/// </summary>
internal sealed class BearerTokenHandler : DelegatingHandler
{
    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var connection = DataverseRequest.GetConnection(request);
        var context = new TokenRequestContext([connection.Environment.DefaultScope]);
        var token = await connection.Credential.GetTokenAsync(context, cancellationToken).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
