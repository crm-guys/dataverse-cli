using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class SiteMapCommandTests : IDisposable
{
    private const string AppId = "30000000-0000-0000-0000-000000000001";
    private const string SiteMapId = "50000000-0000-0000-0000-000000000001";
    private const string Xml =
        """
        <SiteMap><Area Id="sales"><Titles><Title LCID="1033" Title="Sales" /><Title LCID="1031" Title="Vertrieb" /></Titles><Group Id="people"><SubArea Id="account" Entity="account" /><SubArea Id="help" Url="https://contoso.com/help"><Titles><Title LCID="1033" Title="Help" /></Titles></SubArea></Group></Area></SiteMap>
        """;

    private readonly DvHarness _dv = new();

    public SiteMapCommandTests() => SchemaResponses.CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();

    public void Dispose() => _dv.Dispose();

    private static string[] Lines(DvResult result) => result.Output.TrimEnd().Split(Environment.NewLine);

    private FakeHttpHandler RespondApp(bool hasSiteMap) => _dv.Http
        .Respond(HttpStatusCode.OK, Page(Record(
            ("appmoduleid", AppId), ("appmoduleidunique", AppId), ("uniquename", "cts_sales"), ("name", "Sales Hub"), ("ismanaged", false))))
        .Respond(HttpStatusCode.OK, hasSiteMap ? Page(Record(("objectid", SiteMapId), ("componenttype", 62))) : Page());

    private FakeHttpHandler RespondSiteMap(bool draft = false)
    {
        var record = Record(
            ("sitemapid", SiteMapId), ("sitemapname", "Sales Hub"), ("sitemapnameunique", "cts_sales"), ("ismanaged", false),
            ("componentstate", draft ? 1 : 0), ("sitemapxml", Xml));
        return RespondApp(hasSiteMap: true).Respond(HttpStatusCode.OK, Page(record)).Respond(HttpStatusCode.OK, record);
    }

    private FakeHttpHandler RespondLanguages() => _dv.Http
        .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1033 } ] }""")
        .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1033, 1031 ] }""");

    [Fact]
    public async Task Show_lists_the_entries_as_a_tree()
    {
        RespondSiteMap(draft: true);
        RespondLanguages();

        var result = await _dv.RunOkAsync("app", "sitemap", "show", "--app", "cts_sales", "--language", "1031");

        Assert.Equal(
            [
                "Site map of app 'cts_sales', with unpublished changes:",
                "ID           KIND     TITLE     OPENS",
                "sales        area     Vertrieb",
                "  people     group",
                "    account  subarea            table account",
                "    help     subarea  Help      https://contoso.com/help",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Show_writes_the_tree_as_json()
    {
        RespondSiteMap();
        RespondLanguages();

        var json = (await _dv.RunOkAsync("app", "sitemap", "show", "--app", "cts_sales", "--all-languages", "--json")).Json();

        Assert.False(json.GetProperty("hasDraft").GetBoolean());
        var area = json.GetProperty("areas")[0];
        Assert.Equal("area", area.GetProperty("kind").GetString());
        Assert.Equal("Vertrieb", area.GetProperty("titles").GetProperty("1031").GetString());
        var subarea = area.GetProperty("entries")[0].GetProperty("entries")[0];
        Assert.Equal("table", subarea.GetProperty("target").GetProperty("kind").GetString());
        Assert.Equal("account", subarea.GetProperty("target").GetProperty("value").GetString());
        Assert.False(subarea.TryGetProperty("entries", out _));
    }

    [Fact]
    public async Task Create_names_the_entries_and_the_table_it_added()
    {
        RespondApp(hasSiteMap: false).Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false))).Respond(HttpStatusCode.OK, Page());
        _dv.Http.RespondSchemaContext().RespondCreated("sitemaps", SiteMapId).Respond(HttpStatusCode.NoContent);

        var result = await _dv.RunOkAsync("app", "sitemap", "create", "--app", "cts_sales", "--table", "Account", "--group", "people", "--group-title", "People");

        Assert.Equal(
            [
                "Created the site map of app 'cts_sales':",
                "  add area 'main_area'",
                "  add group 'people'",
                "  add subarea 'account'",
                "  add table 'account' to the app",
                "Saved as a draft. Take it live with: dv publish --app cts_sales",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Move_sorts_in_the_order_given_and_mentions_a_draft()
    {
        RespondSiteMap(draft: true).Respond(HttpStatusCode.NoContent);

        var result = await _dv.RunOkAsync("app", "sitemap", "move", "--app", "cts_sales", "--id", "help", "--id", "account", "--to", "people");

        Assert.Equal(
            [
                "Changed the site map of app 'cts_sales':",
                "  move subarea 'help'",
                "  move subarea 'account'",
                "The site map had unpublished changes before, possibly someone else's work. Publishing takes them live too: dv publish --app cts_sales",
            ],
            Lines(result));
    }

    [Fact]
    public async Task Dry_run_reports_the_change_as_json_and_changes_nothing()
    {
        RespondSiteMap();

        var json = (await _dv.RunOkAsync("app", "sitemap", "remove", "--app", "cts_sales", "--id", "help", "--dry-run", "--json")).Json();

        Assert.True(json.GetProperty("dryRun").GetBoolean());
        Assert.Equal("change", json.GetProperty("action").GetString());
        var entry = Assert.Single(json.GetProperty("entries").EnumerateArray());
        Assert.Equal("subarea", entry.GetProperty("kind").GetString());
        Assert.Equal("help", entry.GetProperty("id").GetString());
        Assert.Equal(SiteMapId, json.GetProperty("siteMap").GetProperty("id").GetString());
        Assert.All(_dv.Http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task An_existing_entry_that_differs_is_reported()
    {
        RespondSiteMap();
        RespondLanguages();

        var result = await _dv.RunOkAsync("app", "sitemap", "add-area", "--app", "cts_sales", "--id", "sales", "--title", "Other");

        Assert.Equal("Nothing to change in the site map of app 'cts_sales'.", Lines(result)[0]);
        Assert.StartsWith("The entry exists already, but with another title.", Lines(result)[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_table_alone_changes_the_app_and_not_the_site_map()
    {
        RespondSiteMap().Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false))).Respond(HttpStatusCode.NoContent);

        var result = await _dv.RunOkAsync("app", "sitemap", "add-subarea", "--app", "cts_sales", "--group", "people", "--table", "account");

        Assert.Equal(["Changed app 'cts_sales':", "  add table 'account' to the app"], Lines(result)[..2]);
    }

    [Theory]
    [InlineData("add-subarea", "--group", "people")]
    [InlineData("add-subarea", "--group", "people", "--table", "account", "--url", "https://contoso.com")]
    [InlineData("add-subarea", "--table", "account")]
    [InlineData("add-subarea", "--group", "people", "--url", "https://contoso.com", "--title", "Help")]
    [InlineData("add-subarea", "--group", "people", "--url", "https://contoso.com", "--id", "help")]
    [InlineData("add-subarea", "--group", "people", "--dashboard", "Sales", "--id", "start", "--title", "Start")]
    [InlineData("add-subarea", "--group", "people", "--before", "account", "--table", "lead")]
    [InlineData("add-group", "--id", "more", "--title", "More")]
    [InlineData("add-group", "--id", "more-people", "--title", "More", "--area", "sales")]
    [InlineData("move", "--id", "account")]
    [InlineData("create")]
    public async Task Incomplete_input_is_a_usage_error(string command, params string[] options)
    {
        var result = await _dv.RunAsync(["app", "sitemap", command, "--app", "cts_sales", .. options]);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(_dv.Http.Requests);
    }
}
