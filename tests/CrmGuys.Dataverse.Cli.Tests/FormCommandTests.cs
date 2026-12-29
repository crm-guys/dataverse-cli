using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class FormCommandTests : IDisposable
{
    private const string FormId = "10000000-0000-0000-0000-000000000001";
    private const string Script = "cts_/scripts/account.js";
    private const string EmptyXml = """<form><tabs><tab name="general"><control id="name" datafieldname="name" /></tab></tabs></form>""";

    private static readonly string[] Target = ["--table", "account", "--form", "Information", "--library", Script];

    private static readonly string HandlerXml = EmptyXml.Replace(
        "</form>",
        $"""<formLibraries><Library name="{Script}" libraryUniqueId="1" /></formLibraries><events><event name="onload"><Handlers><Handler functionName="Contoso.onLoad" libraryName="{Script}" handlerUniqueId="2" enabled="true" passExecutionContext="false" /></Handlers></event></events></form>""",
        StringComparison.Ordinal);

    private readonly DvHarness _dv = new();

    public FormCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    private FakeHttpHandler RespondForm(string unpublished, string? published = null) => _dv.Http
        .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)))
        .Respond(HttpStatusCode.OK, Page(Record(("formid", FormId), ("name", "Information"), ("type", 2), ("formactivationstate", 1), ("ismanaged", false))))
        .Respond(HttpStatusCode.OK, Record(("formid", FormId), ("formxml", published ?? unpublished)))
        .Respond(HttpStatusCode.OK, Record(("formid", FormId), ("formxml", unpublished)));

    private FakeHttpHandler RespondFormAndScript(string formXml) =>
        RespondForm(formXml).Respond(HttpStatusCode.OK, Page(Record(("name", Script), ("webresourcetype", 3))));

    private string SavedXml() => JsonDocument.Parse(_dv.Http.Requests[^1].Body!).RootElement.GetProperty("formxml").GetString()!;

    private static string[] Lines(DvResult result) => result.Output.TrimEnd().Split(Environment.NewLine);

    [Fact]
    public async Task Add_library_says_how_to_publish_the_draft()
    {
        RespondFormAndScript(EmptyXml).Respond(HttpStatusCode.NoContent);

        var result = await _dv.RunOkAsync(["form", "add-library", .. Target]);

        Assert.Equal(
            [
                "Changed main form 'Information' of table 'account':",
                $"  add script '{Script}'",
                "Saved as a draft. Take it live with: dv publish --table account",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Add_handler_reports_the_change_as_json()
    {
        RespondFormAndScript(EmptyXml).Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync(
            ["form", "add-handler", .. Target, "--event", "onChange", "--column", "name", "--function", "Contoso.onName", "--parameters", "'a', 5", "--no-execution-context", "--json"])).Json();

        var form = json.GetProperty("form");
        Assert.Equal(FormId, form.GetProperty("id").GetString());
        Assert.Equal("main", form.GetProperty("type").GetString());
        Assert.Equal("account", form.GetProperty("table").GetString());
        Assert.Equal(Script, json.GetProperty("library").GetString());
        var handler = json.GetProperty("handler");
        Assert.Equal("onChange", handler.GetProperty("event").GetString());
        Assert.Equal("name", handler.GetProperty("column").GetString());
        Assert.False(handler.GetProperty("passExecutionContext").GetBoolean());
        Assert.Equal("'a', 5", handler.GetProperty("parameters").GetString());
        Assert.Equal(["addLibrary", "addHandler"], json.GetProperty("changes").EnumerateArray().Select(c => c.GetString()));
        Assert.False(json.GetProperty("dryRun").GetBoolean());
        Assert.False(json.GetProperty("hadDraft").GetBoolean());
        Assert.Contains("parameters=\"'a', 5\" passExecutionContext=\"false\"", SavedXml(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dry_run_of_add_handler_writes_nothing_and_warns_of_a_draft()
    {
        RespondForm(EmptyXml, "<form />").Respond(HttpStatusCode.OK, Page(Record(("name", Script), ("webresourcetype", 3))));

        var result = await _dv.RunOkAsync(["form", "add-handler", .. Target, "--event", "tabstatechange", "--tab", "general", "--function", "Contoso.onTab", "--dry-run"]);

        Assert.Equal(
            [
                "Would change main form 'Information' of table 'account':",
                $"  add script '{Script}'",
                "  call Contoso.onTab on tabstatechange of 'general'",
                "The form had unpublished changes before, possibly someone else's work. Publishing takes them live too: dv publish --table account",
            ],
            Lines(result));
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task Add_handler_names_the_settings_of_an_existing_one_that_differ()
    {
        RespondForm(HandlerXml);

        var result = await _dv.RunOkAsync(["form", "add-handler", .. Target, "--event", "onload", "--function", "Contoso.onLoad"]);

        Assert.Equal(
            [
                "Nothing to change on main form 'Information' of table 'account'.",
                "The form calls Contoso.onLoad already, but with another setting for passExecutionContext. It was left as it is; remove it with 'dv form remove-handler' to register it anew.",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Remove_handler_and_library_name_what_they_removed()
    {
        RespondForm(HandlerXml).Respond(HttpStatusCode.NoContent);
        var handler = (await _dv.RunOkAsync(["form", "remove-handler", .. Target, "--event", "onload", "--function", "Contoso.onLoad", "--json"])).Json();
        Assert.Equal("removeHandler", Assert.Single(handler.GetProperty("changes").EnumerateArray()).GetString());
        Assert.False(handler.GetProperty("handler").TryGetProperty("passExecutionContext", out _));

        RespondForm(SavedXml()).Respond(HttpStatusCode.NoContent);
        var library = await _dv.RunOkAsync(["form", "remove-library", .. Target]);
        Assert.Equal($"  remove script '{Script}'", Lines(library)[1]);
        Assert.Equal(EmptyXml, SavedXml());
    }

    [Fact]
    public async Task Remove_library_reports_a_conflict_while_the_form_uses_it()
    {
        RespondForm(HandlerXml);

        var result = await _dv.RunAsync(["form", "remove-library", .. Target, "--json"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("conflict", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Theory]
    [InlineData("--event", "onclick", "--function", "f")]
    [InlineData("--event", "onchange", "--function", "f")]
    [InlineData("--event", "onload", "--tab", "general", "--function", "f")]
    [InlineData("--event", "onload")]
    public async Task Add_handler_refuses_an_incomplete_event(params string[] options)
    {
        var result = await _dv.RunAsync(["form", "add-handler", .. Target, .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }
}
