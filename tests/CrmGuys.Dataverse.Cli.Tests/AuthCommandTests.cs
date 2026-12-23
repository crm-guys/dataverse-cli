using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class AuthCommandTests : IDisposable
{
    private const string SdkSample = "51f81489-12ee-4a9e-aaae-a2591f45987d";
    private const string OwnApp = "44444444-4444-4444-4444-444444444444";
    private const string Secret = "not-a-real-secret";

    private readonly DvHarness _dv = new();

    public AuthCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Interactive_login_without_a_client_id_names_the_sdk_sample_and_opens_no_browser()
    {
        var result = await _dv.RunAsync("auth", "login", "--json");

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("usage", error.GetProperty("kind").GetString());
        Assert.Contains("--client-id sdk-sample", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Identity.SignIns);
    }

    [Theory]
    [InlineData("'azure-cli' is not a client ID", "--client-id", "azure-cli")]
    [InlineData("'contoso.onmicrosoft.com' is not a tenant ID", "--client-id", "sdk-sample", "--tenant", "contoso.onmicrosoft.com")]
    [InlineData("device-code", "--client-id", "sdk-sample", "--mode", "device-code")]
    public async Task Invalid_login_options_are_usage_errors(string reason, params string[] options)
    {
        var result = await _dv.RunAsync(["auth", "login", .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("usage", error.GetProperty("kind").GetString());
        Assert.Contains(reason, error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Identity.SignIns);
    }

    [Fact]
    public async Task Interactive_login_finds_the_tenant_signs_in_and_records_it_in_the_profile()
    {
        _dv.Http.Respond(HttpStatusCode.Unauthorized, configure: r => r.Headers.TryAddWithoutValidation(
            "WWW-Authenticate",
            $"Bearer authorization_uri=https://login.microsoftonline.com/{DvHarness.Tenant}/oauth2/authorize, resource_id=https://contoso.crm4.dynamics.com/"));

        var result = await _dv.RunOkAsync("auth", "login", "--client-id", "sdk-sample", "--json");

        var auth = result.Json().GetProperty("auth");
        Assert.Equal("interactive", auth.GetProperty("mode").GetString());
        Assert.Equal(SdkSample, auth.GetProperty("clientId").GetString());
        Assert.Equal("sdk-sample", auth.GetProperty("clientAlias").GetString());
        Assert.Equal(DvHarness.Tenant, auth.GetProperty("tenantId").GetString());
        Assert.Equal("someone@contoso.com", auth.GetProperty("account").GetString());
        Assert.Contains("Opening the browser to sign in to https://contoso.crm4.dynamics.com", result.Error, StringComparison.Ordinal);
        Assert.Null(Assert.Single(_dv.Http.Requests).Header("Authorization"));
        Assert.Equal(new Guid(SdkSample), new ProfileStore(_dv.Home).Get("dev").Auth?.ClientId);
    }

    [Fact]
    public async Task A_later_login_reuses_the_profile_s_app()
    {
        await _dv.SignInAsync();

        await _dv.RunOkAsync("auth", "login", "--tenant", DvHarness.Tenant);

        Assert.Equal(new Guid(SdkSample), _dv.Identity.SignIns[1].App.ClientId);
    }

    [Fact]
    public async Task Missing_approval_prints_the_admin_consent_url_and_the_sdk_sample_login()
    {
        _dv.Identity.SignInFailure = new MsalServiceException("invalid_request", "AADSTS90094: The grant requires admin permission.");

        var result = await _dv.RunAsync("auth", "login", "--client-id", OwnApp, "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        var consentUrl = $"https://login.microsoftonline.com/{DvHarness.Tenant}/adminconsent?client_id={OwnApp}";
        Assert.Equal("approvalRequired", error.GetProperty("kind").GetString());
        Assert.Equal(DvHarness.Tenant, error.GetProperty("tenantId").GetString());
        Assert.Equal(OwnApp, error.GetProperty("clientId").GetString());
        Assert.Equal(consentUrl, error.GetProperty("adminConsentUrl").GetString());
        Assert.Equal("dv auth login --profile dev --client-id sdk-sample", error.GetProperty("loginCommand").GetString());
        Assert.Equal("AADSTS90094", error.GetProperty("entraErrorCode").GetString());
        Assert.Contains($"  {consentUrl}", result.Error, StringComparison.Ordinal);
        Assert.Contains("  dv auth login --profile dev --client-id sdk-sample", result.Error, StringComparison.Ordinal);
        Assert.Single(_dv.Identity.SignIns);
        Assert.Null(new ProfileStore(_dv.Home).Get("dev").Auth);
    }

    [Fact]
    public async Task Missing_approval_of_the_sdk_sample_offers_only_the_admin_consent_url()
    {
        _dv.Identity.SignInFailure = new MsalServiceException("invalid_grant", "AADSTS65001: The user or administrator has not consented to use the application.");

        var result = await _dv.RunAsync("auth", "login", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        var error = result.Json().GetProperty("error");
        Assert.Equal(JsonValueKind.Null, error.GetProperty("loginCommand").ValueKind);
        Assert.DoesNotContain("--client-id sdk-sample", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sign_in_cancelled_in_the_browser_exits_with_1()
    {
        _dv.Identity.SignInFailure = new MsalClientException(MsalError.AuthenticationCanceledError, "User canceled authentication.");

        var result = await _dv.RunAsync("auth", "login", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("signInCancelled", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Without_an_encrypted_cache_login_names_the_opt_in()
    {
        _dv.Identity.SignInFailure = new MsalCachePersistenceException("Persistence check failed.");

        var result = await _dv.RunAsync("auth", "login", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("tokenCacheUnavailable", error.GetProperty("kind").GetString());
        Assert.Contains("dv auth login --profile dev --allow-unencrypted-token-cache", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_unencrypted_cache_opt_in_is_passed_on_and_recorded()
    {
        await _dv.RunOkAsync("auth", "login", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--allow-unencrypted-token-cache");

        Assert.True(_dv.Identity.SignIns[0].App.Cache.AllowUnencrypted);
        Assert.True(new ProfileStore(_dv.Home).Get("dev").Auth?.AllowUnencryptedTokenCache);
    }

    [Fact]
    public async Task Client_secret_login_without_the_secret_variable_is_a_configuration_error()
    {
        var result = await _dv.RunAsync("auth", "login", "--mode", "client-secret", "--client-id", OwnApp, "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("configuration", error.GetProperty("kind").GetString());
        Assert.Equal(["DV_CLIENT_SECRET"], error.GetProperty("variables").EnumerateArray().Select(v => v.GetString()));
        Assert.Contains("no command-line option for the secret", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_secret_login_names_the_app_once()
    {
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = Secret;

        var output = (await _dv.RunOkAsync("auth", "login", "--mode", "client-secret", "--client-id", OwnApp, "--tenant", DvHarness.Tenant)).Output;

        Assert.Equal(
            $"Signed in profile 'dev' to https://contoso.crm4.dynamics.com as app {OwnApp} (tenant {DvHarness.Tenant}).",
            output.TrimEnd());
    }

    [Fact]
    public async Task Interactive_login_names_the_account_and_the_app()
    {
        var output = (await _dv.SignInAsync()).Output;

        Assert.Equal(
            $"Signed in profile 'dev' to https://contoso.crm4.dynamics.com as someone@contoso.com (tenant {DvHarness.Tenant}, app {SdkSample} (sdk-sample)).",
            output.TrimEnd());
    }

    [Theory]
    [InlineData("sdk-sample")]
    [InlineData(SdkSample)]
    public async Task Client_secret_login_refuses_the_sdk_sample(string clientId)
    {
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = Secret;

        var result = await _dv.RunAsync("auth", "login", "--mode", "client-secret", "--client-id", clientId, "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Identity.ClientRequests);
    }

    [Fact]
    public async Task Client_secret_login_records_the_app_but_never_the_secret()
    {
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = Secret;

        var json = (await _dv.RunOkAsync("auth", "login", "--mode", "client-secret", "--client-id", OwnApp, "--tenant", DvHarness.Tenant, "--json")).Json();

        Assert.Equal("client-secret", json.GetProperty("auth").GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("auth").GetProperty("account").ValueKind);
        Assert.Equal(Secret, Assert.Single(_dv.Identity.ClientRequests).Secret);
        Assert.DoesNotContain(Secret, File.ReadAllText(_dv.Home.ProfilesFile), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_unencrypted_cache_opt_in_does_not_apply_to_client_secrets()
    {
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = Secret;

        var result = await _dv.RunAsync("auth", "login", "--mode", "client-secret", "--client-id", OwnApp, "--allow-unencrypted-token-cache");

        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public async Task Broker_login_signs_in_through_the_windows_broker_and_records_it()
    {
        var result = await _dv.RunOkAsync("auth", "login", "--mode", "broker", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal("broker", result.Json().GetProperty("auth").GetProperty("mode").GetString());
        Assert.True(Assert.Single(_dv.Identity.SignIns).App.UsesBroker);
        Assert.Contains("Opening the Windows sign-in for https://contoso.crm4.dynamics.com", result.Error, StringComparison.Ordinal);
        Assert.Equal(AuthMode.Broker, new ProfileStore(_dv.Home).Get("dev").Auth?.Mode);
    }

    [Fact]
    public async Task A_later_login_keeps_signing_in_through_the_broker()
    {
        await _dv.RunOkAsync("auth", "login", "--mode", "broker", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant);

        await _dv.RunOkAsync("auth", "login", "--tenant", DvHarness.Tenant);

        Assert.True(_dv.Identity.SignIns[1].App.UsesBroker);
        Assert.Equal(new Guid(SdkSample), _dv.Identity.SignIns[1].App.ClientId);
    }

    [Fact]
    public async Task The_unencrypted_cache_opt_in_does_not_apply_to_the_broker()
    {
        var result = await _dv.RunAsync("auth", "login", "--mode", "broker", "--client-id", "sdk-sample", "--allow-unencrypted-token-cache", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Windows keeps the tokens", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Identity.SignIns);
    }

    [Fact]
    public async Task Broker_login_on_a_machine_without_the_broker_is_a_usage_error()
    {
        _dv.Identity.SupportsBroker = false;

        var result = await _dv.RunAsync("auth", "login", "--mode", "broker", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("works on Windows only", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Identity.SignIns);
    }

    [Fact]
    public async Task A_tenant_that_requires_a_managed_device_gets_the_broker_login()
    {
        _dv.Identity.SignInFailure = new MsalServiceException("access_denied", "AADSTS53000: Device is not in required device state: compliant.");

        var result = await _dv.RunAsync("auth", "login", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant, "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("managedDeviceRequired", error.GetProperty("kind").GetString());
        Assert.Equal("AADSTS53000", error.GetProperty("entraErrorCode").GetString());
        Assert.Equal("dv auth login --profile dev --mode broker", error.GetProperty("loginCommand").GetString());
        Assert.Contains("  dv auth login --profile dev --mode broker", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_of_a_broker_profile_says_that_windows_keeps_the_tokens()
    {
        await _dv.RunOkAsync("auth", "login", "--mode", "broker", "--client-id", "sdk-sample", "--tenant", DvHarness.Tenant);

        var auth = (await _dv.RunOkAsync("auth", "status")).Output;
        var overview = (await _dv.RunOkAsync("status")).Output;

        Assert.Contains("Sign-in:      broker", auth, StringComparison.Ordinal);
        Assert.Contains("Account:      someone@contoso.com", auth, StringComparison.Ordinal);
        Assert.Contains("Token cache:  kept by Windows (sign-in broker)", auth, StringComparison.Ordinal);
        Assert.Contains("Signed in:    yes", auth, StringComparison.Ordinal);
        Assert.Contains("Sign-in:      broker, someone@contoso.com (app sdk-sample)", overview, StringComparison.Ordinal);
        Assert.All(_dv.Identity.SilentRequests, request => Assert.Equal("dv-dev.broker", request.App.Cache.Name));
    }

    [Fact]
    public async Task Logout_signs_out_and_status_then_says_so()
    {
        await _dv.SignInAsync();

        var logout = (await _dv.RunOkAsync("auth", "logout", "--json")).Json();
        var status = (await _dv.RunOkAsync("auth", "status", "--json")).Json();

        Assert.True(logout.GetProperty("wasSignedIn").GetBoolean());
        Assert.Equal("dv-dev", Assert.Single(_dv.Identity.SignOuts).App.Cache.Name);
        Assert.False(status.GetProperty("signedIn").GetBoolean());
        Assert.Equal("signInRequired", status.GetProperty("problem").GetString());
        Assert.Equal(SdkSample, status.GetProperty("auth").GetProperty("clientId").GetString());
    }

    [Fact]
    public async Task Status_of_a_profile_that_never_signed_in_exits_with_0()
    {
        var result = await _dv.RunOkAsync("auth", "status");

        Assert.Contains("Sign-in:      (not signed in yet)", result.Output, StringComparison.Ordinal);
        Assert.Contains("Signed in:    no; Profile 'dev' has not signed in.", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_gets_a_token_without_opening_the_browser()
    {
        await _dv.SignInAsync();

        var json = (await _dv.RunOkAsync("auth", "status", "--json")).Json();

        Assert.True(json.GetProperty("signedIn").GetBoolean());
        Assert.Equal("dev", json.GetProperty("profile").GetString());
        Assert.Equal("default", json.GetProperty("source").GetString());
        Assert.Equal("someone@contoso.com", json.GetProperty("auth").GetProperty("account").GetString());
        Assert.Single(_dv.Identity.SignIns);
        Assert.Single(_dv.Identity.SilentRequests);
    }

    [Fact]
    public async Task Environment_variables_configure_a_run_without_a_profile()
    {
        SetPipelineVariables();
        LocalProfileFile.Write(_dv.WorkingDirectory, "someone-elses-profile");

        var json = (await _dv.RunOkAsync("auth", "status", "--json")).Json();
        var text = (await _dv.RunOkAsync("status")).Output;

        Assert.Equal(JsonValueKind.Null, json.GetProperty("profile").ValueKind);
        Assert.Equal("environmentVariables", json.GetProperty("source").GetString());
        Assert.Equal("https://fabrikam.crm.dynamics.com", json.GetProperty("environment").GetString());
        Assert.Equal("client-secret", json.GetProperty("auth").GetProperty("mode").GetString());
        Assert.True(json.GetProperty("signedIn").GetBoolean());
        Assert.Contains("Profile:      (none; DV_ENVIRONMENT_URL configures this run)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DV_CLIENT_SECRET", "status")]
    [InlineData("DV_TENANT_ID", "status")]
    [InlineData("DV_CLIENT_SECRET", "auth", "status")]
    [InlineData("DV_CLIENT_ID", "publisher", "list")]
    public async Task A_missing_variable_fails_cleanly_and_names_it(string missing, params string[] command)
    {
        SetPipelineVariables();
        _dv.EnvironmentVariables.Remove(missing);

        var result = await _dv.RunAsync([.. command, "--json"]);

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("configuration", error.GetProperty("kind").GetString());
        Assert.Equal([missing], error.GetProperty("variables").EnumerateArray().Select(v => v.GetString()));
        Assert.StartsWith("error: A run without a profile needs", result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
        Assert.Empty(_dv.Identity.ClientRequests);
    }

    [Fact]
    public async Task A_pipeline_run_refuses_the_sdk_sample_as_its_app()
    {
        SetPipelineVariables();
        _dv.EnvironmentVariables["DV_CLIENT_ID"] = "sdk-sample";

        var result = await _dv.RunAsync("auth", "status", "--json");

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("configuration", error.GetProperty("kind").GetString());
        Assert.Equal("DV_CLIENT_ID", error.GetProperty("variables")[0].GetString());
    }

    [Fact]
    public async Task A_pipeline_run_signs_in_with_the_secret_and_keeps_affinity_apart_from_profiles()
    {
        SetPipelineVariables();
        _dv.Http.Respond(HttpStatusCode.OK, """{ "value": [] }""", r => r.Headers.TryAddWithoutValidation("Set-Cookie", "ARRAffinity=abc; path=/"));

        await _dv.RunOkAsync("publisher", "list");

        var app = Assert.Single(_dv.Identity.ClientRequests);
        Assert.Equal((new Guid(OwnApp), new Guid(DvHarness.Tenant), Secret), (app.ClientId, app.TenantId, app.Secret));
        Assert.StartsWith("https://fabrikam.crm.dynamics.com/", _dv.Http.Requests[0].Uri.ToString(), StringComparison.Ordinal);
        Assert.Equal("ARRAffinity=abc", new AffinityStore(_dv.Home).Get(AffinityStore.EnvironmentScope, "fabrikam.crm.dynamics.com"));
    }

    [Fact]
    public async Task A_pipeline_run_signs_in_with_a_service_connection()
    {
        SetServiceConnectionVariables();
        _dv.Http.Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-token" }""").Respond(HttpStatusCode.OK, """{ "value": [] }""");

        await _dv.RunOkAsync("publisher", "list");

        Assert.Equal(["ado-token"], _dv.Identity.Assertions);
        Assert.StartsWith("https://fabrikam.crm.dynamics.com/", _dv.Http.Requests[1].Uri.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Auth_status_reports_the_service_connection_and_no_tokens()
    {
        SetServiceConnectionVariables();
        _dv.Http.Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-token" }""").Respond(HttpStatusCode.OK, """{ "oidcToken": "ado-token" }""");

        var text = (await _dv.RunOkAsync("auth", "status")).Output;
        var json = await _dv.RunOkAsync("auth", "status", "--json");

        Assert.Contains("Sign-in:      service-connection", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Account:", text, StringComparison.Ordinal);
        Assert.Equal("service-connection", json.Json().GetProperty("auth").GetProperty("mode").GetString());
        Assert.True(json.Json().GetProperty("signedIn").GetBoolean());
        Assert.DoesNotContain("-token", text + json.Output + json.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refusal_by_azure_devops_fails_the_command()
    {
        SetServiceConnectionVariables();
        _dv.Http.Respond(HttpStatusCode.Forbidden);

        var result = await _dv.RunAsync("publisher", "list", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("authentication", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Contains("Azure DevOps refused", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("auth", "login", "--client-id", "sdk-sample")]
    [InlineData("auth", "logout")]
    public async Task A_pipeline_run_has_nothing_to_log_in_or_out(params string[] command)
    {
        SetPipelineVariables();

        var result = await _dv.RunAsync([.. command, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("dv auth status", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Selecting_a_profile_in_a_pipeline_run_is_a_conflict()
    {
        SetPipelineVariables();

        var result = await _dv.RunAsync("status", "--profile", "dev", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("configuration", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Commands_that_change_a_profile_need_one()
    {
        SetPipelineVariables();

        var result = await _dv.RunAsync("solution", "select", "contoso_core", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("configuration", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    private void SetServiceConnectionVariables()
    {
        SetPipelineVariables();
        _dv.EnvironmentVariables.Remove("DV_CLIENT_SECRET");
        _dv.EnvironmentVariables["DV_SERVICE_CONNECTION_ID"] = "66666666-6666-6666-6666-666666666666";
        _dv.EnvironmentVariables["SYSTEM_ACCESSTOKEN"] = "job-token";
        _dv.EnvironmentVariables["SYSTEM_OIDCREQUESTURI"] = "https://dev.azure.com/contoso/_apis/distributedtask/oidctoken";
    }

    private void SetPipelineVariables()
    {
        _dv.EnvironmentVariables["DV_ENVIRONMENT_URL"] = "https://fabrikam.crm.dynamics.com";
        _dv.EnvironmentVariables["DV_TENANT_ID"] = DvHarness.Tenant;
        _dv.EnvironmentVariables["DV_CLIENT_ID"] = OwnApp;
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = Secret;
    }
}
