using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class PublishCommandTests : IDisposable
{
    private const string ViewId = "20000000-0000-0000-0000-000000000001";

    private readonly DvHarness _dv = new();

    public PublishCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Publish_publishes_the_named_tables_and_web_resources_in_one_request()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page(Table("contact", custom: false)))
            .Respond(HttpStatusCode.OK, Page("""{ "webresourceid": "88888888-8888-8888-8888-888888888888", "name": "cts_/main.js" }"""))
            .RespondNoTableDrafts(tables: 2)
            .RespondNoWebResourceDraft("88888888-8888-8888-8888-888888888888")
            .Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("publish", "--table", "account", "--table", "contact", "--web-resource", "cts_/main.js", "--json")).Json();

        Assert.False(json.GetProperty("all").GetBoolean());
        Assert.Equal(["account", "contact"], json.GetProperty("tables").EnumerateArray().Select(t => t.GetString()));
        Assert.Empty(json.GetProperty("choices").EnumerateArray());
        Assert.Equal("cts_/main.js", Assert.Single(json.GetProperty("webResources").EnumerateArray()).GetString());
        Assert.False(json.GetProperty("dryRun").GetBoolean());
        Assert.Empty(json.GetProperty("drafts").EnumerateArray());
        Assert.Equal(["form", "view", "chart", "webResource"], json.GetProperty("draftsCover").EnumerateArray().Select(k => k.GetString()));
        var publish = _dv.Http.Requests[^1];
        Assert.EndsWith("/PublishXml", publish.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains(
            "<entity>account</entity><entity>contact</entity>",
            JsonDocument.Parse(publish.Body!).RootElement.GetProperty("ParameterXml").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_names_what_it_published()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).RespondNoTableDrafts().Respond(HttpStatusCode.NoContent);

        var output = (await _dv.RunOkAsync("publish", "--table", "account")).Output;

        Assert.Equal(
            [
                "Published table 'account'.",
                "No drafts of forms, views, charts or web resources went live.",
                "Drafts of columns, table properties, the ribbon, choices and apps are not listed.",
            ],
            output.TrimEnd().Split(Environment.NewLine));
    }

    [Fact]
    public async Task Publish_publishes_an_app_by_its_unique_name()
    {
        const string AppId = "30000000-0000-0000-0000-000000000001";
        _dv.Http.Respond(HttpStatusCode.OK, Page(DraftResponses.Record(
                ("appmoduleid", AppId), ("appmoduleidunique", AppId), ("uniquename", "cts_sales"), ("name", "Sales"), ("ismanaged", false))))
            .Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("publish", "--app", "CTS_Sales", "--json")).Json();

        Assert.Equal("cts_sales", Assert.Single(json.GetProperty("apps").EnumerateArray()).GetString());
        Assert.Equal(
            $"<importexportxml><appmodules><appmodule>{AppId}</appmodule></appmodules></importexportxml>",
            JsonDocument.Parse(_dv.Http.Requests[^1].Body!).RootElement.GetProperty("ParameterXml").GetString());
    }

    [Fact]
    public async Task Dry_run_lists_the_drafts_that_would_go_live_and_publishes_nothing()
    {
        var view = (string fetchXml) => DraftResponses.Record(
            ("savedqueryid", ViewId), ("name", "Active Accounts"), ("returnedtypecode", "account"), ("fetchxml", fetchXml), ("layoutxml", "<grid />"));
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(view("<fetch />")))
            .Respond(HttpStatusCode.OK, Page(view("<fetch top=\"5\" />")))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page());

        var json = (await _dv.RunOkAsync("publish", "--table", "account", "--dry-run", "--json")).Json();

        Assert.True(json.GetProperty("dryRun").GetBoolean());
        var draft = Assert.Single(json.GetProperty("drafts").EnumerateArray());
        Assert.Equal("view", draft.GetProperty("kind").GetString());
        Assert.Equal(ViewId, draft.GetProperty("id").GetString());
        Assert.Equal("Active Accounts", draft.GetProperty("name").GetString());
        Assert.Equal("account", draft.GetProperty("table").GetString());
        Assert.Equal("fetchxml", Assert.Single(draft.GetProperty("changed").EnumerateArray()).GetString());
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Dry_run_shows_the_drafts_as_a_table_for_people()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page("""{ "webresourceid": "88888888-8888-8888-8888-888888888888", "name": "cts_/main.js" }"""))
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("webresourceid", "88888888-8888-8888-8888-888888888888"), ("name", "cts_/main.js"), ("content", "YQ==")))
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("webresourceid", "88888888-8888-8888-8888-888888888888"), ("name", "cts_/main.js"), ("content", "Yg==")));

        var output = (await _dv.RunOkAsync("publish", "--web-resource", "cts_/main.js", "--dry-run")).Output;

        Assert.Equal(
            [
                "Would publish web resource 'cts_/main.js'.",
                "Drafts that would go live:",
                "KIND          TABLE  NAME          ID                                    CHANGED",
                "web resource         cts_/main.js  88888888-8888-8888-8888-888888888888  content",
            ],
            output.TrimEnd().Split(Environment.NewLine));
    }

    [Fact]
    public async Task Publish_all_publishes_everything()
    {
        _dv.Http.Respond(HttpStatusCode.OK, """{ "AsyncOperationId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa" }""")
            .Respond(HttpStatusCode.OK, """{ "statecode": 3, "statuscode": 30 }""");

        var result = await _dv.RunOkAsync("publish", "--all", "--json");

        var json = result.Json();
        Assert.True(json.GetProperty("all").GetBoolean());
        Assert.Equal("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", json.GetProperty("systemJobId").GetString());
        Assert.EndsWith("/PublishAllXmlAsync", _dv.Http.Requests[0].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("system job aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--all", "--table", "account")]
    [InlineData("--all", "--app", "cts_sales")]
    [InlineData("--all", "--dry-run")]
    public async Task Publish_needs_either_names_or_all(params string[] options)
    {
        var result = await _dv.RunAsync(["publish", .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Publish_of_an_unknown_table_fails_without_publishing()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("publish", "--table", "cts_missing", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("dataverse", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Single(_dv.Http.Requests);
    }
}
