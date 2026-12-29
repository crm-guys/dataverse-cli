using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class AppCommandTests : IDisposable
{
    private const string AppId = "30000000-0000-0000-0000-000000000001";
    private const string ViewId = "20000000-0000-0000-0000-000000000001";
    private const string OtherViewId = "20000000-0000-0000-0000-000000000002";

    private static readonly string View = ViewJson(ViewId, "Open Accounts");

    private readonly DvHarness _dv = new();

    public AppCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    private static string ViewJson(string id, string name) => Record(
        ("savedqueryid", id), ("name", name), ("returnedtypecode", "account"), ("querytype", 0), ("statecode", 0));

    private FakeHttpHandler RespondApp(params string[] held) => _dv.Http
        .Respond(HttpStatusCode.OK, Page(Record(
            ("appmoduleid", AppId), ("appmoduleidunique", AppId), ("uniquename", "cts_sales"), ("name", "Sales"), ("ismanaged", false))))
        .Respond(HttpStatusCode.OK, Page([.. held.Select(id => Record(("objectid", id)))]));

    private static string[] Lines(DvResult result) => result.Output.TrimEnd().Split(Environment.NewLine);

    private FakeHttpHandler RespondFirstView()
    {
        var table = SchemaResponses.Table("account", custom: false);
        var tableId = System.Text.Json.JsonDocument.Parse(table).RootElement.GetProperty("MetadataId").GetString()!;
        return RespondApp(tableId)
            .Respond(HttpStatusCode.OK, Page(View))
            .Respond(HttpStatusCode.OK, Page(table))
            .Respond(HttpStatusCode.OK, Page(View, ViewJson(OtherViewId, "All Accounts")));
    }

    [Fact]
    public async Task Add_component_warns_of_the_views_it_hides_and_says_how_to_publish()
    {
        RespondFirstView().Respond(HttpStatusCode.NoContent);

        var result = await _dv.RunOkAsync("app", "add-component", "--app", "cts_sales", "--view", ViewId);

        Assert.Equal(
            [
                "Added view 'Open Accounts' of table 'account' to app 'cts_sales'.",
                "The app showed all views or forms of a type because it selected none. Once published, it shows only the selected ones, and no longer these:",
                "KIND  TABLE    NAME          ID",
                $"view  account  All Accounts  {OtherViewId}",
                "To keep one of them, add it too.",
                "Saved as a draft. Take it live with: dv publish --app cts_sales",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Dry_run_reports_the_change_as_json_and_changes_nothing()
    {
        RespondFirstView();

        var json = (await _dv.RunOkAsync("app", "add-component", "--app", "cts_sales", "--view", ViewId, "--dry-run", "--json")).Json();

        Assert.Equal("cts_sales", json.GetProperty("app").GetProperty("uniqueName").GetString());
        Assert.True(json.GetProperty("dryRun").GetBoolean());
        var added = Assert.Single(json.GetProperty("added").EnumerateArray());
        Assert.Equal("view", added.GetProperty("kind").GetString());
        Assert.Equal(ViewId, added.GetProperty("id").GetString());
        Assert.Equal("account", added.GetProperty("table").GetString());
        Assert.Equal(OtherViewId, Assert.Single(json.GetProperty("hidden").EnumerateArray()).GetProperty("id").GetString());
        Assert.Empty(json.GetProperty("unchanged").EnumerateArray());
        Assert.Empty(json.GetProperty("missingTables").EnumerateArray());
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Add_component_leaves_what_the_app_holds_and_names_a_missing_table()
    {
        RespondApp(OtherViewId)
            .Respond(HttpStatusCode.OK, Page(View, ViewJson(OtherViewId, "All Accounts")))
            .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)));

        var result = await _dv.RunOkAsync("app", "add-component", "--app", "cts_sales", "--view", ViewId, "--view", OtherViewId, "--dry-run");

        Assert.Equal(
            [
                "App 'cts_sales' holds view 'All Accounts' of table 'account' already; left it unchanged.",
                "Would add view 'Open Accounts' of table 'account' to app 'cts_sales'.",
                "App 'cts_sales' does not hold table 'account' itself. Add it with: dv app sitemap add-subarea --app cts_sales --table account --group <id>",
            ],
            Lines(result));
    }

    [Theory]
    [InlineData("--app", "cts_sales")]
    [InlineData("--view", ViewId)]
    [InlineData("--app", "cts_sales", "--view", "Open Accounts")]
    public async Task Add_component_refuses_an_incomplete_command_line(params string[] options)
    {
        var result = await _dv.RunAsync(["app", "add-component", .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }
}
