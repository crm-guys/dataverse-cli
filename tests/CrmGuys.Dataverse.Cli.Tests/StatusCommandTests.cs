using System.Text.Json;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class StatusCommandTests : IDisposable
{
    private readonly DvHarness _dv = new();

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Without_any_profile_status_fails_and_says_how_to_create_one()
    {
        var result = await _dv.RunAsync("status", "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("profile", error.GetProperty("kind").GetString());
        Assert.Contains("dv profile create", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_shows_the_default_profile_and_its_source()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com");

        var json = (await _dv.RunOkAsync("status", "--json")).Json();
        var text = (await _dv.RunOkAsync("status")).Output;

        Assert.Equal("default", json.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("localFile").ValueKind);
        Assert.Equal("https://contoso.crm4.dynamics.com", json.GetProperty("profile").GetProperty("environment").GetString());
        Assert.Contains("dev (selected by the default profile)", text, StringComparison.Ordinal);
        Assert.Contains("Publisher:    (none)", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_profile_option_overrides_the_environment_variable()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com");
        await _dv.RunOkAsync("profile", "create", "test", "-e", "https://fabrikam.crm.dynamics.com");
        _dv.EnvironmentVariables["DV_PROFILE"] = "dev";

        var json = (await _dv.RunOkAsync("status", "--profile", "test", "--json")).Json();

        Assert.Equal("test", json.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal("option", json.GetProperty("source").GetString());
    }

    [Fact]
    public async Task With_json_nothing_but_the_document_goes_to_stdout()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com");

        var result = await _dv.RunOkAsync("status", "--json");

        using var document = JsonDocument.Parse(result.Output);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
    }
}
