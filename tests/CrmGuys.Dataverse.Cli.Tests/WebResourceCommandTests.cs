using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class WebResourceCommandTests : IDisposable
{
    private const string Id = "33333333-3333-3333-3333-333333333333";
    private const string OldId = "44444444-4444-4444-4444-444444444444";

    private readonly DvHarness _dv = new();

    public WebResourceCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Dry_run_reports_the_changes_as_json()
    {
        Files("dist/cts_/main.js", "dist/cts_/main.js.map");
        RespondUpdate();

        var result = await _dv.RunOkAsync("webresource", "deploy", "dist", "--solution", "contoso_core", "--dry-run", "--json");

        var json = result.Json();
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
        Assert.True(json.GetProperty("dryRun").GetBoolean());
        Assert.Equal(0, json.GetProperty("unchanged").GetInt32());
        var change = Assert.Single(json.GetProperty("changes").EnumerateArray());
        Assert.Equal(("update", "cts_/main.js"), (change.GetProperty("action").GetString(), change.GetProperty("name").GetString()));
        Assert.Equal(["content"], change.GetProperty("changed").EnumerateArray().Select(c => c.GetString()));
        var kept = Assert.Single(json.GetProperty("kept").EnumerateArray());
        Assert.Equal(("cts_/old.js", "notPruned"), (kept.GetProperty("name").GetString(), kept.GetProperty("reason").GetString()));
        Assert.Contains("Left out 1 file of the folder (.map).", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Uri.AbsolutePath.EndsWith("$batch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Deploy_takes_files_and_solution_from_the_config()
    {
        Files("dist/main.js");
        Write("dv_sync.json", """{ "solution": "contoso_core", "webresources": { "files": [{ "uniquename": "cts_/main.js", "file": "dist/main.js" }] } }""");
        RespondUpdate();
        _dv.Http.Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        var output = (await _dv.RunOkAsync("webresource", "deploy")).Output;

        Assert.Equal(
            [
                "Made 1 change in solution 'contoso_core'; 0 up to date:",
                "ACTION  NAME          CHANGED",
                "update  cts_/main.js  content",
                "Left in the solution, although not among the files:",
                "NAME         REASON",
                "cts_/old.js  only --prune deletes",
            ],
            output.TrimEnd().Split(Environment.NewLine));
        var solution = _dv.Http.Requests.First(r => r.Uri.AbsolutePath.EndsWith("/solutions", StringComparison.Ordinal));
        Assert.Contains("contoso_core", solution.Uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unpublished_changes_of_someone_else_are_an_error()
    {
        Files("dist/cts_/main.js");
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Solution))
            .Respond(HttpStatusCode.OK, Page(Version("cts_/main.js", "b2xk")))
            .Respond(HttpStatusCode.OK, Page(Version("cts_/main.js", "ZHJhZnQ=")))
            .Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("webresource", "deploy", "dist", "--solution", "contoso_core", "--json");

        Assert.Equal(ExitCodes.Failure, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("unpublishedChanges", error.GetProperty("kind").GetString());
        Assert.Equal("cts_/main.js", Assert.Single(error.GetProperty("drafts").EnumerateArray()).GetProperty("name").GetString());
        Assert.Contains("--overwrite-draft", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deploy_without_files_exits_with_the_usage_code()
    {
        var result = await _dv.RunAsync("webresource", "deploy");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("dv webresource init", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_lists_the_files_of_a_folder()
    {
        Files("dist/scripts/main.js", "dist/scripts/main.1033.resx");

        var json = (await _dv.RunOkAsync("webresource", "init", "dist", "--name-prefix", "cts_/", "--solution", "contoso_core", "--json")).Json();

        Assert.Equal(2, json.GetProperty("files").GetInt32());
        Assert.Equal(
            """
            {
              "solution": "contoso_core",
              "webresources": {
                "files": [
                  {
                    "uniquename": "cts_/scripts/main.js",
                    "file": "dist/scripts/main.js",
                    "languagefiles": [
                      {
                        "uniquename": "cts_/scripts/main.1033.resx",
                        "file": "dist/scripts/main.1033.resx"
                      }
                    ]
                  }
                ]
              }
            }

            """.ReplaceLineEndings("\n"),
            await File.ReadAllTextAsync(Path.Combine(_dv.WorkingDirectory, "dv_sync.json"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Init_writes_an_example_and_never_replaces_a_file_unasked()
    {
        var output = (await _dv.RunOkAsync("webresource", "init")).Output;
        var second = await _dv.RunAsync("webresource", "init");

        Assert.Contains("example entry", output, StringComparison.Ordinal);
        Assert.Contains("It names no solution", output, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Usage, second.ExitCode);
        await _dv.RunOkAsync("webresource", "init", "--force");
        Assert.Equal(ExitCodes.Usage, (await _dv.RunAsync("webresource", "init", "--force", "--name-prefix", "cts_/")).ExitCode);
    }

    private const string Solution = """
        { "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "contoso_core", "version": "1.0.0.0", "ismanaged": false,
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "customizationprefix": "cts" } }
        """;

    private static string Version(string name, string content, string id = Id) =>
        $$"""{ "webresourceid": "{{id}}", "name": "{{name}}", "displayname": "{{name}}", "content": "{{content}}", "ismanaged": false }""";

    // cts_/main.js exists with other content, and the solution also holds cts_/old.js
    private void RespondUpdate() => _dv.Http
        .Respond(HttpStatusCode.OK, Page(Solution))
        .Respond(HttpStatusCode.OK, Page(Version("cts_/main.js", "b2xk")))
        .Respond(HttpStatusCode.OK, Page(Version("cts_/main.js", "b2xk")))
        .Respond(HttpStatusCode.OK, Page($$"""{ "objectid": "{{Id}}" }""", $$"""{ "objectid": "{{OldId}}" }"""))
        .Respond(HttpStatusCode.OK, Page(Version("cts_/old.js", string.Empty, OldId)));

    private void Files(params string[] paths)
    {
        foreach (var path in paths)
        {
            Write(path, path);
        }
    }

    private void Write(string path, string content)
    {
        var full = Path.Combine([_dv.WorkingDirectory, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }
}
