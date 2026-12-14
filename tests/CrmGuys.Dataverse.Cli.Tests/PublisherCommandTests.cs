using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Identity.Client;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class PublisherCommandTests : IDisposable
{
    private const string ContosoJson =
        """{ "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso", "customizationprefix": "cts", "customizationoptionvalueprefix": 12345, "description": null }""";

    private readonly DvHarness _dv = new();

    public PublisherCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task List_writes_publishers_as_json()
    {
        _dv.Http.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{ContosoJson}} ] }""");

        var json = (await _dv.RunOkAsync("publisher", "list", "--json")).Json();

        var publisher = Assert.Single(json.GetProperty("publishers").EnumerateArray());
        Assert.Equal("11111111-1111-1111-1111-111111111111", publisher.GetProperty("id").GetString());
        Assert.Equal("contoso", publisher.GetProperty("uniqueName").GetString());
        Assert.Equal("Contoso", publisher.GetProperty("displayName").GetString());
        Assert.Equal("cts", publisher.GetProperty("prefix").GetString());
        Assert.Equal(12345, publisher.GetProperty("optionValuePrefix").GetInt32());
        Assert.Equal(JsonValueKind.Null, publisher.GetProperty("description").ValueKind);
        Assert.StartsWith("https://contoso.crm4.dynamics.com/api/data/v9.2/publishers", _dv.Http.Requests[0].Uri.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_writes_a_table_without_json()
    {
        _dv.Http.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{ContosoJson}} ] }""");

        var output = (await _dv.RunOkAsync("publisher", "list")).Output;

        Assert.Contains("UNIQUE NAME", output, StringComparison.Ordinal);
        Assert.Contains("contoso      cts", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_sends_the_values_and_writes_the_created_publisher()
    {
        _dv.Http.Respond(HttpStatusCode.Created, ContosoJson);

        var json = (await _dv.RunOkAsync(
            "publisher", "create", "--unique-name", "contoso", "--display-name", "Contoso", "--prefix", "cts", "--option-value-prefix", "12345", "--json")).Json();

        Assert.Equal("contoso", json.GetProperty("publisher").GetProperty("uniqueName").GetString());
        using var body = JsonDocument.Parse(_dv.Http.Requests[0].Body!);
        Assert.Equal(12345, body.RootElement.GetProperty("customizationoptionvalueprefix").GetInt32());
    }

    [Theory]
    [InlineData("--prefix", "CTS")]
    [InlineData("--option-value-prefix", "500")]
    [InlineData("--option-value-prefix", "abc")]
    public async Task Invalid_values_are_usage_errors_and_nothing_is_sent(string option, string value)
    {
        string[] args = ["publisher", "create", "--unique-name", "contoso", "--display-name", "Contoso", "--prefix", "cts", "--json"];
        var index = Array.IndexOf(args, option);
        args = index >= 0 ? [.. args[..(index + 1)], value, .. args[(index + 2)..]] : [.. args, option, value];

        var result = await _dv.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task A_dataverse_error_exits_with_1_and_reports_status_and_code()
    {
        _dv.Http.Respond(HttpStatusCode.Forbidden, """{ "error": { "code": "0x80040220", "message": "Principal user is missing prvReadPublisher privilege." } }""");

        var result = await _dv.RunAsync("publisher", "list", "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("dataverse", error.GetProperty("kind").GetString());
        Assert.Equal(403, error.GetProperty("status").GetInt32());
        Assert.Equal("0x80040220", error.GetProperty("code").GetString());
        Assert.Contains("missing prvReadPublisher privilege. (HTTP 403, 0x80040220)", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_expired_sign_in_exits_with_1_says_how_to_sign_in_again_and_sends_nothing()
    {
        _dv.Identity.SilentFailure = new MsalUiRequiredException("invalid_grant", "AADSTS70043: The refresh token has expired.");

        var result = await _dv.RunAsync("publisher", "list", "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("signInRequired", error.GetProperty("kind").GetString());
        Assert.Equal("AADSTS70043", error.GetProperty("entraErrorCode").GetString());
        Assert.EndsWith("Sign in with: dv auth login --profile dev", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
        Assert.Single(_dv.Identity.SignIns);
    }

    [Fact]
    public async Task A_profile_that_has_not_signed_in_sends_nothing_and_opens_no_browser()
    {
        await _dv.RunOkAsync("profile", "create", "test", "-e", "https://fabrikam.crm.dynamics.com");

        var result = await _dv.RunAsync("publisher", "list", "--profile", "test", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("signInRequired", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
        Assert.Single(_dv.Identity.SignIns);
    }

    [Fact]
    public async Task The_token_is_requested_for_the_environment_from_the_profile_s_sign_in()
    {
        _dv.Http.Respond(HttpStatusCode.OK, """{ "value": [] }""");

        await _dv.RunOkAsync("publisher", "list");

        Assert.Equal("Bearer token-1", _dv.Http.Requests[0].Header("Authorization"));
        var session = Assert.Single(_dv.Identity.SilentRequests);
        Assert.Equal("dv-dev", session.App.Cache.Name);
        Assert.Equal("https://contoso.crm4.dynamics.com/.default", _dv.Identity.RequestedScopes[^1]);
    }

    [Fact]
    public async Task Without_a_profile_nothing_is_sent()
    {
        await _dv.RunOkAsync("profile", "delete", "dev");

        var result = await _dv.RunAsync("publisher", "list");

        Assert.Equal(1, result.ExitCode);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Affinity_cookies_are_kept_under_the_profile_name()
    {
        _dv.Http.Respond(HttpStatusCode.OK, """{ "value": [] }""", r => r.Headers.TryAddWithoutValidation("Set-Cookie", "ARRAffinity=abc; path=/"));

        await _dv.RunOkAsync("publisher", "list");

        Assert.Equal("ARRAffinity=abc", new AffinityStore(_dv.Home).Get("dev", "contoso.crm4.dynamics.com"));
    }
}
