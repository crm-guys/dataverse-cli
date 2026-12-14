using System.Net;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Authentication;

public sealed class TenantDiscoveryTests : IDisposable
{
    private static readonly EnvironmentUrl Contoso = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com");

    private readonly FakeHttpHandler _http = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _http.Dispose();

    [Fact]
    public async Task The_tenant_comes_from_the_challenge_of_an_unauthenticated_request()
    {
        Challenge("Bearer authorization_uri=https://login.microsoftonline.com/22222222-2222-2222-2222-222222222222/oauth2/authorize, resource_id=https://contoso.crm4.dynamics.com/");

        var tenant = await Discovery().DiscoverAsync(Contoso, Ct);

        Assert.Equal(new Guid("22222222-2222-2222-2222-222222222222"), tenant);
        var request = Assert.Single(_http.Requests);
        Assert.Equal("https://contoso.crm4.dynamics.com/api/data/v9.2/", request.Uri.ToString());
        Assert.Null(request.Header("Authorization"));
    }

    [Fact]
    public async Task A_quoted_authority_is_accepted()
    {
        Challenge("""Bearer authorization_uri="https://login.windows.net/22222222-2222-2222-2222-222222222222/oauth2/authorize", resource_id="https://contoso.crm4.dynamics.com/" """);

        Assert.Equal(new Guid("22222222-2222-2222-2222-222222222222"), await Discovery().DiscoverAsync(Contoso, Ct));
    }

    [Theory]
    [InlineData("Bearer authorization_uri=https://login.microsoftonline.us/22222222-2222-2222-2222-222222222222/oauth2/authorize", "only the public cloud")]
    [InlineData("Bearer authorization_uri=https://login.microsoftonline.com/common/oauth2/authorize", "no tenant ID")]
    [InlineData("Bearer realm=\"\"", "no authority")]
    public async Task A_challenge_without_a_public_cloud_tenant_fails(string challenge, string reason)
    {
        Challenge(challenge);

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() => Discovery().DiscoverAsync(Contoso, Ct));

        Assert.Equal(AuthenticationFailure.TenantNotFound, ex.Reason);
        Assert.Contains(reason, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_other_than_401_fails()
    {
        _http.Respond(HttpStatusCode.NotFound);

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() => Discovery().DiscoverAsync(Contoso, Ct));

        Assert.Equal("Cannot find the tenant of https://contoso.crm4.dynamics.com: it answered HTTP 404 instead of asking for a sign-in.", ex.Message);
    }

    [Fact]
    public async Task An_unreachable_environment_fails()
    {
        _http.Fail(new HttpRequestException("No such host is known."));

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() => Discovery().DiscoverAsync(Contoso, Ct));

        Assert.Equal(AuthenticationFailure.TenantNotFound, ex.Reason);
        Assert.Contains("No such host is known.", ex.Message, StringComparison.Ordinal);
    }

    private void Challenge(string value) =>
        _http.Respond(HttpStatusCode.Unauthorized, configure: r => r.Headers.TryAddWithoutValidation("WWW-Authenticate", value));

    private TenantDiscovery Discovery() => new(new SingleClientFactory(_http));

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
