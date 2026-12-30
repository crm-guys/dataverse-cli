using System.Text.Json;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class ProfileCommandTests : IDisposable
{
    private const string Contoso = "https://contoso.crm4.dynamics.com";
    private const string Fabrikam = "https://fabrikam.crm.dynamics.com";

    private readonly DvHarness _dv = new();

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task The_first_profile_becomes_the_default()
    {
        var result = await _dv.RunOkAsync("profile", "create", "dev", "-e", "contoso.crm4.dynamics.com/main.aspx", "--json");

        var json = result.Json();
        Assert.True(json.GetProperty("isDefault").GetBoolean());
        Assert.Equal("dev", json.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal(Contoso, json.GetProperty("profile").GetProperty("environment").GetString());
        Assert.Equal("dev", new ProfileStore(_dv.Home).DefaultProfileName);
    }

    [Fact]
    public async Task Later_profiles_become_the_default_only_when_asked()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Fabrikam);
        Assert.Equal("dev", new ProfileStore(_dv.Home).DefaultProfileName);

        await _dv.RunOkAsync("profile", "create", "prod", "-e", Fabrikam, "--default");
        Assert.Equal("prod", new ProfileStore(_dv.Home).DefaultProfileName);
    }

    [Fact]
    public async Task Creating_an_existing_profile_fails_with_exit_code_1()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        var result = await _dv.RunAsync("profile", "create", "DEV", "-e", Fabrikam, "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("profile", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task An_invalid_profile_name_is_a_usage_error()
    {
        var result = await _dv.RunAsync("profile", "create", "bad/name", "-e", Contoso);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("not a valid profile name", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }

    [Fact]
    public async Task List_marks_the_default_and_the_active_profile()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Fabrikam);
        _dv.EnvironmentVariables["DV_PROFILE"] = "test";

        var json = (await _dv.RunOkAsync("profile", "list", "--json")).Json();
        var text = (await _dv.RunOkAsync("profile", "list")).Output;

        Assert.Equal("dev", json.GetProperty("defaultProfile").GetString());
        Assert.Equal("test", json.GetProperty("activeProfile").GetString());
        Assert.Equal(["dev", "test"], json.GetProperty("profiles").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Contains("dev (default)", text, StringComparison.Ordinal);
        Assert.Contains("*  test", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_still_works_when_the_selected_profile_is_missing()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        var result = await _dv.RunOkAsync("profile", "list", "--profile", "missing", "--json");

        Assert.Equal(JsonValueKind.Null, result.Json().GetProperty("activeProfile").ValueKind);
        Assert.Contains("'missing'", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Use_global_sets_the_default()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Fabrikam);

        var json = (await _dv.RunOkAsync("profile", "use", "TEST", "--global", "--json")).Json();

        Assert.Equal("test", json.GetProperty("profile").GetString());
        Assert.Equal("test", new ProfileStore(_dv.Home).DefaultProfileName);
    }

    [Fact]
    public async Task Use_local_writes_a_dvprofile_that_selects_the_profile_below_it()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Fabrikam);

        var json = (await _dv.RunOkAsync("profile", "use", "test", "--local", "--json")).Json();

        var path = Path.Combine(_dv.WorkingDirectory, ".dvprofile");
        Assert.Equal(path, json.GetProperty("localFile").GetString());
        Assert.Equal("test\n", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));

        _dv.WorkingDirectory = Directory.CreateDirectory(Path.Combine(_dv.WorkingDirectory, "src", "app")).FullName;
        var status = (await _dv.RunOkAsync("status", "--json")).Json();
        Assert.Equal("test", status.GetProperty("profile").GetProperty("name").GetString());
        Assert.Equal("localFile", status.GetProperty("source").GetString());
        Assert.Equal(path, status.GetProperty("localFile").GetString());
    }

    [Fact]
    public async Task Use_warns_when_something_else_still_selects_another_profile()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Fabrikam);
        _dv.EnvironmentVariables["DV_PROFILE"] = "dev";

        var result = await _dv.RunOkAsync("profile", "use", "test", "--local");

        Assert.Contains("DV_PROFILE environment variable still selects profile 'dev'", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Use_without_global_or_local_is_a_usage_error()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        var result = await _dv.RunAsync("profile", "use", "dev", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Use_of_an_unknown_profile_fails()
    {
        var result = await _dv.RunAsync("profile", "use", "dev", "--global");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("'dev' does not exist", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_removes_the_profile_and_reports_a_cleared_default()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        var result = await _dv.RunOkAsync("profile", "delete", "dev", "--json");

        Assert.True(result.Json().GetProperty("wasDefault").GetBoolean());
        Assert.Contains("No default profile", result.Error, StringComparison.Ordinal);
        Assert.Empty(new ProfileStore(_dv.Home).List());
    }

    [Fact]
    public async Task Delete_removes_the_token_cache_and_affinity_of_the_profile()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);
        await _dv.RunOkAsync("profile", "create", "test", "-e", Contoso);
        await _dv.SignInAsync("dev");
        await _dv.SignInAsync("test");
        var affinity = new AffinityStore(_dv.Home);
        affinity.Set("dev", "contoso.crm4.dynamics.com", "ARRAffinity=a");
        affinity.Set("test", "contoso.crm4.dynamics.com", "ARRAffinity=b");

        await _dv.RunOkAsync("profile", "delete", "Dev");

        var fresh = new AffinityStore(_dv.Home);
        Assert.Null(fresh.Get("dev", "contoso.crm4.dynamics.com"));
        Assert.Equal("ARRAffinity=b", fresh.Get("test", "contoso.crm4.dynamics.com"));
        Assert.Equal(["dv-dev", "dv-dev.broker"], _dv.Identity.DeletedCaches.Select(c => c.Name));
    }

    [Fact]
    public async Task Delete_of_an_unknown_profile_fails()
    {
        var result = await _dv.RunAsync("profile", "delete", "dev");

        Assert.Equal(1, result.ExitCode);
    }

    [Fact]
    public async Task Create_stores_the_label_language()
    {
        var json = (await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso, "--language", "1031", "--json")).Json();

        Assert.Equal(1031, json.GetProperty("profile").GetProperty("language").GetInt32());
        Assert.Equal(1031, new ProfileStore(_dv.Home).Get("dev").Language);
    }

    [Theory]
    [InlineData("german")]
    [InlineData("12")]
    public async Task Create_refuses_an_invalid_language(string language)
    {
        var result = await _dv.RunAsync("profile", "create", "dev", "-e", Contoso, "--language", language);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(new ProfileStore(_dv.Home).List());
    }

    [Fact]
    public async Task Set_changes_the_language_and_base_clears_it()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        await _dv.RunOkAsync("profile", "set", "--language", "1036");
        Assert.Equal(1036, new ProfileStore(_dv.Home).Get("dev").Language);

        var json = (await _dv.RunOkAsync("profile", "set", "--language", "base", "--json")).Json();
        Assert.Null(new ProfileStore(_dv.Home).Get("dev").Language);
        Assert.False(json.GetProperty("profile").TryGetProperty("language", out var language) && language.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task Set_changes_only_the_settings_given()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso, "--language", "1031");

        var output = (await _dv.RunOkAsync("profile", "set", "--read-only", "true")).Output;
        Assert.Equal($"Profile 'dev' is read-only: commands that change {Contoso} fail.", output.TrimEnd());
        Assert.Equal(1031, new ProfileStore(_dv.Home).Get("dev").Language);

        await _dv.RunOkAsync("profile", "set", "--language", "base");
        Assert.True(new ProfileStore(_dv.Home).Get("dev").ReadOnly);

        var json = (await _dv.RunOkAsync("profile", "set", "--read-only", "false", "--json")).Json();
        Assert.False(json.GetProperty("profile").GetProperty("readOnly").GetBoolean());
    }

    [Theory]
    [InlineData]
    [InlineData("--read-only")]
    [InlineData("--read-only", "maybe")]
    public async Task Set_refuses_missing_and_invalid_values(params string[] options)
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", Contoso);

        var result = await _dv.RunAsync(["profile", "set", .. options]);

        Assert.Equal(2, result.ExitCode);
        Assert.False(new ProfileStore(_dv.Home).Get("dev").ReadOnly);
    }

    [Fact]
    public async Task Set_without_a_profile_fails()
    {
        var result = await _dv.RunAsync("profile", "set", "--language", "1031", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("profile", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }
}
