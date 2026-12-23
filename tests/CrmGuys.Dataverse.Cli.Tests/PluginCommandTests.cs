using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class PluginCommandTests : IDisposable
{
    private readonly DvHarness _dv = new();

    public PluginCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Dry_run_reports_what_the_assembly_declares()
    {
        RespondNewAssembly();

        var json = (await _dv.RunOkAsync("plugin", "deploy", Fixtures.PathOf("DaxifPlugins"), "--solution", "contoso_core", "--dry-run", "--json")).Json();

        Assert.Equal("DaxifPlugins", json.GetProperty("assembly").GetString());
        Assert.Equal("sync", json.GetProperty("mode").GetString());
        Assert.True(json.GetProperty("dryRun").GetBoolean());
        var changes = json.GetProperty("changes").EnumerateArray().ToList();
        Assert.All(changes, c => Assert.Equal("create", c.GetProperty("action").GetString()));
        Assert.Equal(
            ["assembly", "type", "type", "type", "step", "step", "step", "step", "image", "customApi", "requestParameter", "responseProperty"],
            changes.Select(c => c.GetProperty("kind").GetString()));
        Assert.Empty(json.GetProperty("kept").EnumerateArray());
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Uri.AbsolutePath.EndsWith("$batch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Deploy_lists_the_changes_for_people()
    {
        RespondNewAssembly();
        _dv.Http.Respond(HttpStatusCode.OK);

        var output = (await _dv.RunOkAsync("plugin", "deploy", Fixtures.PathOf("DaxifPlugins"), "--solution", "contoso_core")).Output;

        Assert.StartsWith("Made 12 changes for assembly 'DaxifPlugins' 0.0.0.0 in solution 'contoso_core':", output, StringComparison.Ordinal);
        Assert.Contains("DaxifPlugins.AccountPlugin: Synchronous Post Update of account", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing.dll", "sync", "Cannot read")]
    [InlineData("missing.dll", "replace", "is not a mode")]
    public async Task Invalid_input_exits_with_the_usage_code(string file, string mode, string expected)
    {
        var result = await _dv.RunAsync("plugin", "deploy", file, "--solution", "contoso_core", "--mode", mode);

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains(expected, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_shows_assemblies_with_their_steps()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page("""{ "pluginassemblyid": "50000000-0000-0000-0000-000000000001", "name": "Contoso.Plugins", "version": "1.2.0.0" }"""))
            .Respond(HttpStatusCode.OK, Page("""{ "plugintypeid": "50000000-0000-0000-0000-000000000002", "typename": "Contoso.P" }"""))
            .Respond(HttpStatusCode.OK, Page("""
                { "sdkmessageprocessingstepid": "50000000-0000-0000-0000-000000000003", "name": "Contoso.P: Update", "stage": 40, "mode": 0, "statecode": 1,
                  "_plugintypeid_value": "50000000-0000-0000-0000-000000000002", "sdkmessageid": { "name": "Update" } }
                """))
            .Respond(HttpStatusCode.OK, Page());

        var output = (await _dv.RunOkAsync("plugin", "list")).Output;

        Assert.Equal(
            ["Contoso.Plugins 1.2.0.0: 1 types, 1 steps, 0 custom APIs", "  step        Contoso.P: Update (disabled)"],
            output.TrimEnd().Split(Environment.NewLine));
    }

    // the solution, no assembly, no components, the messages, the filters of three of them, no custom API
    private void RespondNewAssembly()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(PluginSolution))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(
                Message(1, "Update"), Message(2, "Create"), Message(3, "Delete"), Message(4, "Associate")));
        for (var i = 0; i < 3; i++)
        {
            _dv.Http.Respond(HttpStatusCode.OK, Page("""{ "sdkmessagefilterid": "60000000-0000-0000-0000-000000000001", "primaryobjecttypecode": "account" }"""));
        }

        _dv.Http.Respond(HttpStatusCode.OK, Page());
    }

    private const string PluginSolution = """
        { "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "contoso_core", "version": "1.0.0.0", "ismanaged": false,
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "customizationprefix": "cts" } }
        """;

    private static string Message(int id, string name) => $$"""{ "sdkmessageid": "70000000-0000-0000-0000-00000000000{{id}}", "name": "{{name}}" }""";
}
