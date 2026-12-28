using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class TypeScriptCommandTests : IDisposable
{
    private readonly DvHarness _dv = new();

    public TypeScriptCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Generate_writes_the_declarations_and_reports_them()
    {
        RespondTeam();

        var json = (await _dv.RunOkAsync("typescript", "generate", "--table", "team", "--output", "types", "--json")).Json();

        Assert.Equal((1033, 1), (json.GetProperty("language").GetInt32(), json.GetProperty("tables").GetInt32()));
        var created = json.GetProperty("created").EnumerateArray().Select(c => c.GetString()).ToList();
        Assert.Contains("types/Web/team.d.ts", created);
        Assert.Contains("types/xrm.d.ts", created);
        Assert.All(created, name => Assert.True(File.Exists(Path.Combine(_dv.WorkingDirectory, name!))));
    }

    [Fact]
    public async Task Dry_run_lists_the_files_and_writes_none()
    {
        RespondTeam();
        await File.WriteAllTextAsync(
            Path.Combine(_dv.WorkingDirectory, "dv_sync.json"), """{ "typescript": { "tables": ["team"], "jslib": "lib" } }""", TestContext.Current.CancellationToken);

        var output = (await _dv.RunOkAsync("typescript", "generate", "--dry-run")).Output;

        Assert.Contains("Would create 8, change 0 and delete 0 files; 0 are up to date.", output, StringComparison.Ordinal);
        Assert.Contains("  create  typings/XRM/Web/team.d.ts", output, StringComparison.Ordinal);
        Assert.Contains("  create  lib/dg.xrmquery.web.min.js", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_dv.WorkingDirectory, "typings")));
    }

    [Fact]
    public async Task Generate_without_tables_exits_with_the_usage_code()
    {
        var result = await _dv.RunAsync("typescript", "generate");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("--table", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_adds_the_settings_to_the_file_of_the_web_resources()
    {
        await _dv.RunOkAsync("webresource", "init", "--solution", "contoso_core");

        await _dv.RunOkAsync("typescript", "init", "--solution", "contoso_core", "--language", "1031");

        var content = await File.ReadAllTextAsync(Path.Combine(_dv.WorkingDirectory, "dv_sync.json"), TestContext.Current.CancellationToken);
        Assert.Contains("\"webresources\"", content, StringComparison.Ordinal);
        Assert.Contains("\"language\": 1031", content, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Usage, (await _dv.RunAsync("typescript", "init")).ExitCode);
    }

    // one table without columns, forms and processes, in an environment with one language
    private void RespondTeam()
    {
        const string team = """{ "MetadataId": "30000000-0000-0000-0000-000000000001", "LogicalName": "team", "SchemaName": "Team", "EntitySetName": "teams", "PrimaryIdAttribute": "teamid" }""";
        _dv.Http
            .Respond(HttpStatusCode.OK, Page("""{ "languagecode": 1033 }"""))
            .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [1033] }""")
            .Respond(HttpStatusCode.OK, """{ "LocaleIds": [1033] }""")
            .Respond(HttpStatusCode.OK, Page(team))
            .Respond(HttpStatusCode.OK, team);
        for (var i = 0; i < 4; i++)
        {
            _dv.Http.Respond(HttpStatusCode.OK, Page());
        }
    }
}
