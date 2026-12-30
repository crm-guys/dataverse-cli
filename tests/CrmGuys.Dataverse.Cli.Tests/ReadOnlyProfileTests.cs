using System.Net;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class ReadOnlyProfileTests : IDisposable
{
    private const string Contoso = "https://contoso.crm4.dynamics.com";
    private const string Id = "20000000-0000-0000-0000-000000000001";

    private readonly DvHarness _dv = new();

    public ReadOnlyProfileTests()
    {
        CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();
        _dv.RunOkAsync("profile", "set", "--read-only", "true").GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    public static TheoryData<string> Changes => new(
        "publisher create --unique-name contoso --display-name Contoso --prefix cts",
        "solution create --unique-name contoso_core --display-name Core",
        "solution version set 1.2.0.0",
        "solution version increment minor",
        $"solution add-component --view {Id}",
        "table create --schema-name cts_project --display-name Project --plural-name Projects --primary-column-display-name Name",
        "table delete cts_project --yes",
        "column add text --table cts_project --schema-name cts_code --display-name Code",
        "column update --table cts_project --column cts_code --display-name Code",
        "choice create --schema-name cts_phase --display-name Phase --option One",
        "record create --table account --data {}",
        $"record update --table account --id {Id} --data {{}}",
        "publish --table account",
        "publish --all",
        "plugin deploy <assembly>",
        "webresource deploy dist",
        "form add-library --table account --form Main --library cts_/main.js",
        "form add-handler --table account --form Main --library cts_/main.js --event onload --function Contoso.onLoad",
        "form remove-library --table account --form Main --library cts_/main.js",
        "form remove-handler --table account --form Main --library cts_/main.js --event onload --function Contoso.onLoad",
        $"app add-component --app cts_sales --view {Id}",
        "app sitemap create --app cts_sales --table account",
        "app sitemap add-area --app cts_sales --id cts_area --title Area",
        "app sitemap add-group --app cts_sales --id cts_group --title Group --area cts_area",
        "app sitemap add-subarea --app cts_sales --table account --group cts_group",
        "app sitemap move --app cts_sales --id cts_a --after cts_b",
        "app sitemap set-title --app cts_sales --id cts_a --title Area",
        "app sitemap remove --app cts_sales --id cts_a");

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Commands_that_change_the_environment_fail_before_they_send_anything(string command)
    {
        var file = Path.Combine(_dv.WorkingDirectory, "dist", "cts_", "main.js");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, "x", TestContext.Current.CancellationToken);
        var args = command.Split(' ').Select(a => a == "<assembly>" ? Fixtures.PathOf("DaxifPlugins") : a);

        var result = await _dv.RunAsync([.. args, "--json"]);

        Assert.Equal(ExitCodes.Failure, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("readOnlyProfile", error.GetProperty("kind").GetString());
        Assert.Equal("dev", error.GetProperty("profile").GetString());
        Assert.Equal(Contoso, error.GetProperty("environment").GetString());
        Assert.Contains("'dev'", result.Error, StringComparison.Ordinal);
        Assert.Contains(Contoso, result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Table_delete_fails_without_asking_for_confirmation()
    {
        _dv.Prompter.CanPrompt = true;

        var result = await _dv.RunAsync("table", "delete", "cts_project");

        Assert.Equal(ExitCodes.Failure, result.ExitCode);
        Assert.Empty(_dv.Prompter.Questions);
    }

    [Fact]
    public async Task Reading_still_works()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution()));

        var json = (await _dv.RunOkAsync("solution", "version", "get", "--json")).Json();

        Assert.Equal("1.0.0.0", json.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Dry_run_still_works()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).RespondNoTableDrafts();

        var json = (await _dv.RunOkAsync("publish", "--table", "account", "--dry-run", "--json")).Json();

        Assert.True(json.GetProperty("dryRun").GetBoolean());
        Assert.All(_dv.Http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Selecting_a_solution_keeps_the_profile_read_only()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Solution("contoso_other")));

        await _dv.RunOkAsync("solution", "select", "contoso_other");

        var profile = new ProfileStore(_dv.Home).Get("dev");
        Assert.Equal("contoso_other", profile.Solution!.UniqueName);
        Assert.True(profile.ReadOnly);
    }

    [Fact]
    public async Task Init_does_not_create_a_missing_solution()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page($$"""{ "publisherid": "{{PublisherId}}", "uniquename": "contoso", "friendlyname": "Contoso", "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 }"""));

        var result = await _dv.RunAsync("init", "dev", "--solution", "contoso_new", "--solution-display-name", "New", "--json");

        Assert.Equal("readOnlyProfile", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Equal(2, _dv.Http.Requests.Count);
        Assert.All(_dv.Http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Changes_work_again_after_read_only_is_turned_off()
    {
        await _dv.RunOkAsync("profile", "set", "--read-only", "false");
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Solution()))
            .Respond(HttpStatusCode.NoContent);

        await _dv.RunOkAsync("solution", "version", "set", "1.2.0.0");

        Assert.Equal(HttpMethod.Patch, _dv.Http.Requests[^1].Method);
    }

    [Fact]
    public async Task Status_and_list_show_that_the_profile_is_read_only()
    {
        var json = (await _dv.RunOkAsync("status", "--json")).Json();
        var status = (await _dv.RunOkAsync("status")).Output;
        var list = (await _dv.RunOkAsync("profile", "list")).Output;

        Assert.True(json.GetProperty("profile").GetProperty("readOnly").GetBoolean());
        Assert.Contains("Read-only:    yes", status, StringComparison.Ordinal);
        Assert.EndsWith("contoso_core  yes", list.TrimEnd(), StringComparison.Ordinal);
    }
}
