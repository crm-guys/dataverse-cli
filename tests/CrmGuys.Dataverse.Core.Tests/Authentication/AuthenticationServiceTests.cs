using System.Net;
using Azure.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;
using Microsoft.Identity.Client;

namespace CrmGuys.Dataverse.Core.Tests.Authentication;

public sealed class AuthenticationServiceTests : IDisposable
{
    private static readonly EnvironmentUrl Contoso = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com");
    private static readonly Guid Tenant = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherTenant = new("55555555-5555-5555-5555-555555555555");
    private static readonly Guid OwnApp = new("44444444-4444-4444-4444-444444444444");

    private readonly TempDirectory _temp = new();
    private readonly ProfileStore _store;
    private readonly FakeHttpHandler _http = new();
    private readonly FakeIdentityPlatform _platform = new();
    private readonly Dictionary<string, string> _variables = [];
    private readonly List<string> _notices = [];

    public AuthenticationServiceTests()
    {
        _store = new ProfileStore(new DvHome(_temp.Combine("home")));
        _store.Add(new Profile("Dev", Contoso));
    }

    public void Dispose()
    {
        _http.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Interactive_login_finds_the_tenant_and_records_app_tenant_and_account_in_the_profile()
    {
        Challenge(Tenant);

        var profile = await Service().LoginInteractiveAsync(Dev, new InteractiveLogin(ClientIds.SdkSample, null, false), _notices.Add, Ct);

        var signIn = Assert.Single(_platform.SignIns);
        Assert.Equal(new CachedApp(ClientIds.SdkSample, Tenant, new TokenCacheOptions("dv-dev", false)), signIn.App);
        Assert.Equal(["https://contoso.crm4.dynamics.com/.default"], signIn.Scopes);
        Assert.False(signIn.App.UsesBroker);
        Assert.Empty(_platform.SignOuts);
        var expected = new ProfileAuth(AuthMode.Interactive, ClientIds.SdkSample, Tenant)
        {
            Account = new ProfileAccount(FakeIdentityPlatform.Username, FakeIdentityPlatform.HomeAccountId),
        };
        Assert.Equal(expected, profile.Auth);
        Assert.Equal(expected, Dev.Auth);
        Assert.Equal(
            "Opening the browser to sign in to https://contoso.crm4.dynamics.com (tenant 22222222-2222-2222-2222-222222222222, app 51f81489-12ee-4a9e-aaae-a2591f45987d (sdk-sample))...",
            Assert.Single(_notices));
    }

    [Fact]
    public async Task A_given_tenant_is_used_without_asking_the_environment()
    {
        var profile = await Service().LoginInteractiveAsync(Dev, new InteractiveLogin(OwnApp, OtherTenant, AllowUnencryptedTokenCache: true), _notices.Add, Ct);

        Assert.Empty(_http.Requests);
        Assert.Equal(OtherTenant, profile.Auth?.TenantId);
        Assert.True(profile.Auth?.AllowUnencryptedTokenCache);
        Assert.Equal(new TokenCacheOptions("dv-dev", true), _platform.SignIns[0].App.Cache);
    }

    [Fact]
    public async Task A_new_login_replaces_the_earlier_sign_in_of_the_profile()
    {
        await SignInDevAsync();

        await Service().LoginInteractiveAsync(Dev, new InteractiveLogin(OwnApp, Tenant, false), _notices.Add, Ct);

        Assert.Equal(new SignOut(BrowserApp, null), Assert.Single(_platform.SignOuts));
        Assert.Equal(OwnApp, Dev.Auth?.ClientId);
    }

    [Fact]
    public async Task Missing_approval_stops_with_both_ways_out_and_leaves_the_profile_unchanged()
    {
        _platform.SignInFailure = new MsalServiceException("access_denied", "AADSTS65001: The user or administrator has not consented to use the application.");

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() =>
            Service().LoginInteractiveAsync(Dev, new InteractiveLogin(OwnApp, Tenant, false), _notices.Add, Ct));

        Assert.Equal(AuthenticationFailure.ApprovalRequired, ex.Reason);
        Assert.Equal(new MissingApproval(Tenant, OwnApp), ex.Approval);
        Assert.Equal("Dev", ex.ProfileName);
        Assert.Single(_platform.SignIns);
        Assert.Null(Dev.Auth);
    }

    [Fact]
    public async Task A_sign_in_cancelled_in_the_browser_is_reported_as_cancelled()
    {
        _platform.SignInFailure = new MsalClientException(MsalError.AuthenticationCanceledError, "User canceled authentication.");

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() =>
            Service().LoginInteractiveAsync(Dev, new InteractiveLogin(OwnApp, Tenant, false), _notices.Add, Ct));

        Assert.Equal(AuthenticationFailure.SignInCancelled, ex.Reason);
    }

    [Fact]
    public async Task Client_secret_login_needs_the_secret_in_its_environment_variable()
    {
        var ex = await Assert.ThrowsAsync<ConfigurationException>(() =>
            Service().LoginClientSecretAsync(Dev, new ClientSecretLogin(OwnApp, Tenant), Ct));

        Assert.Equal(["DV_CLIENT_SECRET"], ex.Variables);
        Assert.Empty(_platform.ClientRequests);
    }

    [Fact]
    public async Task Client_secret_login_checks_the_secret_and_records_app_and_tenant_but_never_the_secret()
    {
        await SignInDevAsync();
        _variables["DV_CLIENT_SECRET"] = "not-a-real-secret";
        Challenge(Tenant);

        var profile = await Service().LoginClientSecretAsync(Dev, new ClientSecretLogin(OwnApp, null), Ct);

        var request = Assert.Single(_platform.ClientRequests);
        Assert.Equal((OwnApp, Tenant, "not-a-real-secret"), (request.ClientId, request.TenantId, request.Secret));
        Assert.Equal(new ProfileAuth(AuthMode.ClientSecret, OwnApp, Tenant), profile.Auth);
        Assert.Equal(new SignOut(BrowserApp, null), Assert.Single(_platform.SignOuts));
        Assert.DoesNotContain("not-a-real-secret", File.ReadAllText(_temp.Combine("home", "profiles.json")), StringComparison.Ordinal);
        Assert.DoesNotContain("not-a-real-secret", request.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_secret_leaves_the_profile_unchanged()
    {
        _variables["DV_CLIENT_SECRET"] = "not-a-real-secret";
        _platform.ClientFailure = new MsalServiceException("invalid_client", "AADSTS7000215: Invalid client secret provided.");

        var ex = await Assert.ThrowsAsync<AuthenticationException>(() =>
            Service().LoginClientSecretAsync(Dev, new ClientSecretLogin(OwnApp, Tenant), Ct));

        Assert.Equal(AuthenticationFailure.Failed, ex.Reason);
        Assert.Equal("AADSTS7000215", ex.EntraErrorCode);
        Assert.Null(Dev.Auth);
    }

    [Fact]
    public async Task Logout_removes_the_tokens_and_the_account_but_keeps_app_and_tenant()
    {
        await SignInDevAsync();

        var (profile, wasSignedIn) = await Service().LogoutAsync(Dev, Ct);

        Assert.True(wasSignedIn);
        Assert.Equal(new ProfileAuth(AuthMode.Interactive, ClientIds.SdkSample, Tenant), profile.Auth);
        Assert.Equal(profile, Dev);
        Assert.Equal(new SignOut(BrowserApp, null), Assert.Single(_platform.SignOuts));
    }

    [Fact]
    public async Task Logout_of_a_profile_that_never_signed_in_changes_nothing()
    {
        var (profile, wasSignedIn) = await Service().LogoutAsync(Dev, Ct);

        Assert.False(wasSignedIn);
        Assert.Null(profile.Auth);
        Assert.Empty(_platform.SignOuts);
    }

    [Fact]
    public async Task The_credential_of_an_interactive_profile_never_opens_the_browser()
    {
        await SignInDevAsync();

        var credential = Service().CreateCredential(Target());
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://contoso.crm4.dynamics.com/.default"]), Ct);

        Assert.Equal("token-1", token.Token);
        Assert.Single(_platform.SignIns);
        Assert.Equal(FakeIdentityPlatform.HomeAccountId, Assert.Single(_platform.SilentRequests).HomeAccountId);
    }

    [Fact]
    public async Task A_refresh_that_needs_interaction_requires_signing_in_again()
    {
        await SignInDevAsync();
        _platform.SilentFailure = new MsalUiRequiredException("invalid_grant", "AADSTS50173: The provided grant has expired.");

        var credential = Service().CreateCredential(Target());
        var ex = await Assert.ThrowsAsync<AuthenticationException>(async () =>
            await credential.GetTokenAsync(new TokenRequestContext(["https://contoso.crm4.dynamics.com/.default"]), Ct));

        Assert.Equal(AuthenticationFailure.SignInRequired, ex.Reason);
        Assert.Equal("Dev", ex.ProfileName);
    }

    [Fact]
    public void A_profile_that_has_not_signed_in_has_no_credential()
    {
        var ex = Assert.Throws<AuthenticationException>(() => Service().CreateCredential(Target()));

        Assert.Equal(AuthenticationFailure.SignInRequired, ex.Reason);
        Assert.Equal("Profile 'Dev' has not signed in.", ex.Message);
    }

    [Fact]
    public async Task A_profile_that_signed_out_has_no_credential()
    {
        await SignInDevAsync();
        await Service().LogoutAsync(Dev, Ct);

        var ex = Assert.Throws<AuthenticationException>(() => Service().CreateCredential(Target()));

        Assert.Equal("Profile 'Dev' is signed out.", ex.Message);
    }

    [Fact]
    public async Task A_client_secret_run_reads_the_secret_when_it_connects()
    {
        var target = ConnectionTarget.ForEnvironmentVariables(Contoso, OwnApp, Tenant);
        Assert.Throws<ConfigurationException>(() => Service().CreateCredential(target));

        _variables["DV_CLIENT_SECRET"] = "not-a-real-secret";
        var token = await Service().CreateCredential(target)
            .GetTokenAsync(new TokenRequestContext(["https://contoso.crm4.dynamics.com/.default"]), Ct);

        Assert.Equal("token-1", token.Token);
        Assert.Equal(OwnApp, Assert.Single(_platform.ClientRequests).ClientId);
    }

    [Fact]
    public async Task A_service_connection_run_requests_a_new_azure_devops_token_for_every_token_request()
    {
        SetServiceConnection();
        _http.Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-1" }""").Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-2" }""");
        var credential = Service().CreateCredential(ServiceConnectionTarget);
        var context = new TokenRequestContext(["https://contoso.crm4.dynamics.com/.default"]);

        await credential.GetTokenAsync(context, Ct);
        await credential.GetTokenAsync(context, Ct);

        Assert.Equal(["ado-1", "ado-2"], _platform.Assertions);
        Assert.Same(_platform.FederatedRequests[0], _platform.FederatedRequests[1]);
        Assert.Equal((OwnApp, Tenant), (_platform.FederatedRequests[0].ClientId, _platform.FederatedRequests[0].TenantId));
        Assert.Equal("https://contoso.crm4.dynamics.com/.default", _platform.RequestedScopes[0]);
        var request = _http.Requests[0];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(
            "https://dev.azure.com/contoso/_apis/distributedtask/oidctoken?api-version=7.1&serviceConnectionId=66666666-6666-6666-6666-666666666666",
            request.Uri.ToString());
        Assert.Equal("Bearer job-token", request.Header("Authorization"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, null, "Azure DevOps rejected SYSTEM_ACCESSTOKEN (HTTP 401)")]
    [InlineData(HttpStatusCode.Forbidden, """{ "message": "Not authorized." }""", "refused a token for service connection 66666666-6666-6666-6666-666666666666 (HTTP 403: Not authorized.)")]
    [InlineData(HttpStatusCode.BadRequest, """{ "count": 123, "value": "There is no explicit reference to service connection." }""", "(HTTP 400: There is no explicit reference to service connection.)")]
    [InlineData(HttpStatusCode.BadRequest, null, "a task in the same stage references it by name")]
    [InlineData(HttpStatusCode.NotFound, null, "this pipeline may use it")]
    [InlineData(HttpStatusCode.Found, null, "issued no token")]
    [InlineData(HttpStatusCode.OK, "<html>Sign in</html>", "issued no token")]
    [InlineData(HttpStatusCode.OK, """{ "oidcToken": null }""", "issued no token")]
    [InlineData(HttpStatusCode.InternalServerError, "[]", "issued no token for service connection 66666666-6666-6666-6666-666666666666 (HTTP 500)")]
    public async Task Status_reports_a_refusal_by_azure_devops(HttpStatusCode code, string? body, string expected)
    {
        SetServiceConnection();
        _http.Respond(code, body);

        var status = await Service().GetStatusAsync(ServiceConnectionTarget, Ct);

        Assert.False(status.SignedIn);
        Assert.Equal(AuthenticationFailure.Failed, status.Problem);
        Assert.Contains(expected, status.ProblemMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("job-token", status.ProblemMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_reports_that_azure_devops_cannot_be_reached()
    {
        SetServiceConnection();
        _http.Fail(new HttpRequestException("No such host is known."));

        var status = await Service().GetStatusAsync(ServiceConnectionTarget, Ct);

        Assert.Contains("Azure DevOps cannot be reached", status.ProblemMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_reports_a_missing_federated_credential_as_a_refusal_by_entra()
    {
        SetServiceConnection();
        _http.Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-1" }""");
        _platform.ClientFailure = new MsalServiceException("invalid_client", "AADSTS700213: No matching federated identity record found.");

        var status = await Service().GetStatusAsync(ServiceConnectionTarget, Ct);

        Assert.StartsWith("Entra did not accept the token of the service connection", status.ProblemMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_reports_a_token_or_why_there_is_none()
    {
        var before = await Service().GetStatusAsync(Target(), Ct);
        await SignInDevAsync();
        var signedIn = await Service().GetStatusAsync(Target(), Ct);
        _platform.SilentFailure = new MsalUiRequiredException("invalid_grant", "AADSTS70043: The refresh token has expired.");
        var expired = await Service().GetStatusAsync(Target(), Ct);

        Assert.Equal(new AuthStatus(null, false, AuthenticationFailure.SignInRequired, "Profile 'Dev' has not signed in."), before);
        Assert.True(signedIn.SignedIn);
        Assert.Null(signedIn.Problem);
        Assert.False(expired.SignedIn);
        Assert.Equal(AuthenticationFailure.SignInRequired, expired.Problem);
    }

    [Fact]
    public async Task Forget_removes_the_tokens_of_an_interactive_profile_only()
    {
        await Service().ForgetAsync(Dev, Ct);
        await SignInDevAsync();
        await Service().ForgetAsync(Dev, Ct);

        Assert.Single(_platform.SignOuts);
    }

    [Fact]
    public async Task Delete_token_cache_deletes_the_profiles_cache_whatever_its_sign_in()
    {
        await Service().DeleteTokenCacheAsync(Dev, Ct);
        await SignInDevAsync();
        await Service().DeleteTokenCacheAsync(Dev, Ct);

        Assert.Equal(["dv-dev", "dv-dev.broker", "dv-dev", "dv-dev.broker"], _platform.DeletedCaches.Select(c => c.Name));
        Assert.Empty(_platform.SignOuts);
    }

    [Fact]
    public async Task Broker_login_signs_in_through_the_broker_and_records_it_in_the_profile()
    {
        var profile = await SignInDevThroughBrokerAsync();

        Assert.Equal(BrokerApp, Assert.Single(_platform.SignIns).App);
        Assert.Equal(AuthMode.Broker, profile.Auth?.Mode);
        Assert.Equal(FakeIdentityPlatform.HomeAccountId, profile.Auth?.Account?.HomeAccountId);
        Assert.Equal(
            "Opening the Windows sign-in for https://contoso.crm4.dynamics.com (tenant 22222222-2222-2222-2222-222222222222, app 51f81489-12ee-4a9e-aaae-a2591f45987d (sdk-sample))...",
            Assert.Single(_notices));
    }

    [Fact]
    public async Task Broker_login_without_the_broker_is_refused_before_anything_happens()
    {
        _platform.SupportsBroker = false;

        await Assert.ThrowsAsync<InputException>(() =>
            Service().LoginInteractiveAsync(Dev, new InteractiveLogin(ClientIds.SdkSample, null, false) { UsesBroker = true }, _notices.Add, Ct));

        Assert.Empty(_http.Requests);
        Assert.Empty(_platform.SignIns);
        Assert.Null(Dev.Auth);
    }

    [Fact]
    public async Task Switching_from_the_browser_to_the_broker_removes_the_browser_s_tokens()
    {
        await SignInDevAsync();

        await SignInDevThroughBrokerAsync();

        Assert.Equal(new SignOut(BrowserApp, null), Assert.Single(_platform.SignOuts));
    }

    [Fact]
    public async Task Switching_from_the_broker_to_the_browser_signs_the_broker_account_out()
    {
        await SignInDevThroughBrokerAsync();

        await SignInDevAsync();

        Assert.Equal(new SignOut(BrokerApp, FakeIdentityPlatform.HomeAccountId), Assert.Single(_platform.SignOuts));
        Assert.Equal(AuthMode.Interactive, Dev.Auth?.Mode);
    }

    [Fact]
    public async Task A_new_broker_login_keeps_the_same_account_and_signs_out_another()
    {
        await SignInDevThroughBrokerAsync();
        await SignInDevThroughBrokerAsync();
        Assert.Empty(_platform.SignOuts);

        _platform.Account = new SignedInAccount("other@contoso.com", "other-home-account");
        await SignInDevThroughBrokerAsync();

        Assert.Equal(new SignOut(BrokerApp, FakeIdentityPlatform.HomeAccountId), Assert.Single(_platform.SignOuts));
        Assert.Equal("other-home-account", Dev.Auth?.Account?.HomeAccountId);
    }

    [Fact]
    public async Task Logout_of_a_broker_profile_signs_out_only_its_own_account()
    {
        await SignInDevThroughBrokerAsync();

        var (profile, wasSignedIn) = await Service().LogoutAsync(Dev, Ct);

        Assert.True(wasSignedIn);
        Assert.Null(profile.Auth?.Account);
        Assert.Equal(new SignOut(BrokerApp, FakeIdentityPlatform.HomeAccountId), Assert.Single(_platform.SignOuts));
    }

    [Fact]
    public async Task The_credential_of_a_broker_profile_gets_its_tokens_from_the_broker()
    {
        await SignInDevThroughBrokerAsync();

        await Service().CreateCredential(Target()).GetTokenAsync(new TokenRequestContext(["https://contoso.crm4.dynamics.com/.default"]), Ct);

        Assert.Equal(new InteractiveSession(BrokerApp, FakeIdentityPlatform.HomeAccountId), Assert.Single(_platform.SilentRequests));
    }

    [Fact]
    public async Task Deleting_the_token_cache_of_a_broker_profile_signs_its_account_out_as_well()
    {
        await SignInDevThroughBrokerAsync();

        await Service().DeleteTokenCacheAsync(Dev, Ct);

        Assert.Equal(new SignOut(BrokerApp, FakeIdentityPlatform.HomeAccountId), Assert.Single(_platform.SignOuts));
        Assert.Equal(["dv-dev", "dv-dev.broker"], _platform.DeletedCaches.Select(c => c.Name));
    }

    private static CachedApp BrowserApp => new(ClientIds.SdkSample, Tenant, new TokenCacheOptions("dv-dev", false));

    private static CachedApp BrokerApp => new(ClientIds.SdkSample, Tenant, new TokenCacheOptions("dv-dev.broker", false)) { UsesBroker = true };

    private Profile Dev => _store.Get("dev");

    private ConnectionTarget Target() => ConnectionTarget.ForProfile(new ResolvedProfile(Dev, ProfileSource.Default, null));

    private Task<Profile> SignInDevAsync() =>
        Service().LoginInteractiveAsync(Dev, new InteractiveLogin(ClientIds.SdkSample, Tenant, false), _notices.Add, Ct);

    private Task<Profile> SignInDevThroughBrokerAsync() =>
        Service().LoginInteractiveAsync(Dev, new InteractiveLogin(ClientIds.SdkSample, Tenant, false) { UsesBroker = true }, _notices.Add, Ct);

    private void Challenge(Guid tenant) =>
        _http.Respond(HttpStatusCode.Unauthorized, configure: r => r.Headers.TryAddWithoutValidation(
            "WWW-Authenticate",
            $"Bearer authorization_uri=https://login.microsoftonline.com/{tenant}/oauth2/authorize, resource_id=https://contoso.crm4.dynamics.com/"));

    private static ConnectionTarget ServiceConnectionTarget =>
        ConnectionTarget.ForEnvironmentVariables(Contoso, OwnApp, Tenant, AuthMode.ServiceConnection);

    private void SetServiceConnection()
    {
        _variables["DV_SERVICE_CONNECTION_ID"] = "66666666-6666-6666-6666-666666666666";
        _variables["SYSTEM_ACCESSTOKEN"] = "job-token";
        _variables["SYSTEM_OIDCREQUESTURI"] = "https://dev.azure.com/contoso/_apis/distributedtask/oidctoken";
    }

    private AuthenticationService Service() =>
        new(_store, _platform, new TenantDiscovery(new SingleClientFactory(_http)), new ServiceConnectionTokens(new SingleClientFactory(_http)), new EnvironmentVariables(_variables.GetValueOrDefault));

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
