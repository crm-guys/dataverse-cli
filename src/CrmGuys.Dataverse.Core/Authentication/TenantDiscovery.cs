using System.Net;
using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// Finds the Entra tenant of an environment from the challenge Dataverse answers an
/// unauthenticated request with: <c>WWW-Authenticate: Bearer authorization_uri=https://login.microsoftonline.com/&lt;tenant-id&gt;/oauth2/authorize</c>.
/// </summary>
public sealed partial class TenantDiscovery
{
    /// <summary>The name of the HTTP client that sends the unauthenticated request.</summary>
    public const string HttpClientName = "CrmGuys.Dataverse.Discovery";

    private static readonly string[] PublicCloudAuthorities = ["login.microsoftonline.com", "login.windows.net"];

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>Creates the discovery.</summary>
    /// <param name="httpClientFactory">Supplies the HTTP client named <see cref="HttpClientName"/>.</param>
    public TenantDiscovery(IHttpClientFactory httpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>Finds the tenant of an environment.</summary>
    /// <param name="environment">The environment.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The tenant ID.</returns>
    /// <exception cref="AuthenticationException">
    /// The environment cannot be reached or does not answer with a challenge naming a tenant of the
    /// public cloud; <see cref="AuthenticationException.Reason"/> is <see cref="AuthenticationFailure.TenantNotFound"/>.
    /// </exception>
    public async Task<Guid> DiscoverAsync(EnvironmentUrl environment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var http = _httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(environment.WebApiBase, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw NotFound(environment, $"the environment cannot be reached ({ex.Message})", ex);
        }

        using (response)
        {
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                throw NotFound(environment, $"it answered HTTP {(int)response.StatusCode} instead of asking for a sign-in");
            }

            var challenge = response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var values)
                ? values.Select(v => AuthorizationUri().Match(v)).FirstOrDefault(m => m.Success)
                : null;
            if (challenge is null || !Uri.TryCreate(challenge.Groups["uri"].Value, UriKind.Absolute, out var authority))
            {
                throw NotFound(environment, "its sign-in challenge names no authority");
            }

            if (!PublicCloudAuthorities.Contains(authority.Host, StringComparer.OrdinalIgnoreCase))
            {
                throw NotFound(environment, $"it signs in at {authority.Host}; only the public cloud (login.microsoftonline.com) is supported");
            }

            var segment = authority.Segments.Length > 1 ? authority.Segments[1].TrimEnd('/') : string.Empty;
            return Guid.TryParse(segment, out var tenantId) && tenantId != Guid.Empty
                ? tenantId
                : throw NotFound(environment, $"its sign-in challenge names no tenant ID ({authority})");
        }
    }

    private static AuthenticationException NotFound(EnvironmentUrl environment, string reason, Exception? inner = null) =>
        new(AuthenticationFailure.TenantNotFound, $"Cannot find the tenant of {environment}: {reason}.", inner);

    [GeneratedRegex("""authorization_uri="?(?<uri>[^",\s]+)""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuthorizationUri();
}
