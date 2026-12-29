using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.SiteMaps;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Core.Tests.SiteMaps;

public sealed class SiteMapServiceTests : IDisposable
{
    private const string AppId = "30000000-0000-0000-0000-000000000001";
    private const string SiteMapId = "50000000-0000-0000-0000-000000000001";
    private const string TableId = "40000000-0000-0000-0000-000000000001";
    private const string Xml =
        """<SiteMap><Area Id="sales"><Group Id="people"><SubArea Id="account" Entity="account"><Titles><Title LCID="1033" Title="Accounts" /></Titles></SubArea></Group><Group Id="more" /></Area></SiteMap>""";

    private readonly WebApiHarness _api = new();
    private readonly List<string> _notices = [];

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SiteMapService Service() => new(_api.CreateClient()) { Notice = _notices.Add };

    private IEnumerable<RecordedRequest> Writes => _api.Handler.Requests.Where(r => r.Method != HttpMethod.Get);

    private FakeHttpHandler RespondApp(bool hasSiteMap, params string[] held) => _api.Handler
        .Respond(HttpStatusCode.OK, Page(Record(
            ("appmoduleid", AppId), ("appmoduleidunique", AppId), ("uniquename", "cts_sales"), ("name", "Sales Hub"), ("ismanaged", false))))
        .Respond(HttpStatusCode.OK, Page(
        [
            .. held.Select(id => Record(("objectid", id), ("componenttype", 1))),
            .. hasSiteMap ? [Record(("objectid", SiteMapId), ("componenttype", 62))] : Array.Empty<string>(),
        ]));

    private static string SiteMapJson(string xml, bool draft = false, bool managed = false) => Record(
        ("sitemapid", SiteMapId), ("sitemapname", "Sales Hub"), ("sitemapnameunique", "cts_sales"), ("ismanaged", managed),
        ("componentstate", draft ? 1 : 0), ("sitemapxml", xml));

    private FakeHttpHandler RespondSiteMap(string published = Xml, string? draft = null, bool managed = false, string[]? held = null) =>
        RespondApp(hasSiteMap: true, held ?? [])
            .Respond(HttpStatusCode.OK, Page(SiteMapJson(draft ?? published, draft is not null, managed)))
            .Respond(HttpStatusCode.OK, SiteMapJson(published));

    private static string ProjectTable() => Page(TableServiceTests.TableJson("cts_project", id: TableId));

    private static NewSiteMapEntry Subarea(SiteMapTargetKind kind, string value, string id = "cts_project", string? title = null) =>
        new(SiteMapEntryKind.Subarea, id, title is null ? null : LabelText.Parse(title)) { Target = new SiteMapTarget(kind, value) };

    private static NewSiteMapEntry Entry(SiteMapEntryKind kind, string id, string? title = null) =>
        new(kind, id, title is null ? null : LabelText.Parse(title));

    private string SavedXml()
    {
        var update = Assert.Single(Writes, r => r.Method == HttpMethod.Patch);
        Assert.EndsWith($"/sitemaps({SiteMapId})", update.Uri.AbsolutePath, StringComparison.Ordinal);
        return JsonDocument.Parse(update.Body!).RootElement.GetProperty("sitemapxml").GetString()!;
    }

    private Task<SiteMapChange> CreateAsync(bool preview = false) => Service().CreateAsync(
        "cts_sales",
        Entry(SiteMapEntryKind.Area, "main_area"),
        Entry(SiteMapEntryKind.Group, "main_group", "Customers|1031=Kunden"),
        Subarea(SiteMapTargetKind.Table, "cts_project"),
        "contoso_core",
        preview,
        Ct);

    private FakeHttpHandler RespondLanguages() => _api.Handler
        .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1033 } ] }""")
        .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1033, 1031 ] }""");

    private void RespondNoSiteMap()
    {
        RespondApp(hasSiteMap: false)
            .Respond(HttpStatusCode.OK, ProjectTable())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(SolutionJson()));
        RespondLanguages();
    }

    private static string SolutionJson() =>
        """
        { "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "contoso_core", "friendlyname": "Contoso Core", "version": "1.0.0.0", "ismanaged": false,
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 } }
        """;

    [Fact]
    public async Task Create_saves_a_complete_site_map_and_connects_it_with_the_table()
    {
        RespondNoSiteMap();
        _api.Handler
            .Respond(HttpStatusCode.NoContent, configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/sitemaps({SiteMapId})"))
            .Respond(HttpStatusCode.NoContent);

        var change = await CreateAsync();

        Assert.Equal(SiteMapAction.Create, change.Action);
        Assert.Equal(new SiteMap(Guid.Parse(SiteMapId), "cts_sales", "Sales Hub", false), change.SiteMap);
        Assert.Equal(["area 'main_area'", "group 'main_group'", "subarea 'cts_project'"], change.Entries.Select(e => e.ToString()));
        Assert.Equal("cts_project", change.AddedTable);
        var writes = Writes.ToList();
        Assert.Equal(2, writes.Count);
        Assert.EndsWith("/sitemaps", writes[0].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", writes[0].Header("MSCRM.SolutionUniqueName"));
        var body = JsonDocument.Parse(writes[0].Body!).RootElement;
        Assert.Equal("cts_sales", body.GetProperty("sitemapnameunique").GetString());
        Assert.True(body.GetProperty("isappaware").GetBoolean());
        var area = Assert.Single(new SiteMapDocument(body.GetProperty("sitemapxml").GetString()!).Read([1031], false));
        Assert.Equal("Sales Hub", area.Title);
        Assert.Equal("Kunden", area.Entries![0].Title);
        Assert.Null(area.Entries[0].Entries![0].Title);
        Assert.EndsWith("/AddAppComponents", writes[1].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(
            $$"""{"AppId":"{{AppId}}","Components":[{"@odata.type":"Microsoft.Dynamics.CRM.sitemap","sitemapid":"{{SiteMapId}}"},"""
                + $$"""{"@odata.type":"Microsoft.Dynamics.CRM.cts_project","cts_projectid":"{{TableId}}"}]}""",
            writes[1].Body);
    }

    [Fact]
    public async Task Create_only_previews_when_asked_to()
    {
        RespondNoSiteMap();

        var change = await CreateAsync(preview: true);

        Assert.Equal(SiteMapAction.Create, change.Action);
        Assert.Null(change.SiteMap.Id);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Create_leaves_an_existing_site_map_alone()
    {
        RespondSiteMap();

        var change = await CreateAsync();

        Assert.Equal(SiteMapAction.None, change.Action);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Create_connects_a_site_map_that_an_earlier_run_left_behind()
    {
        RespondApp(hasSiteMap: false, TableId)
            .Respond(HttpStatusCode.OK, ProjectTable())
            .Respond(HttpStatusCode.OK, Page(SiteMapJson(Xml)))
            .Respond(HttpStatusCode.NoContent);

        var change = await CreateAsync();

        Assert.Equal(SiteMapAction.Connect, change.Action);
        Assert.Null(change.AddedTable);
        Assert.Contains("sitemapnameunique eq 'cts_sales'", Uri.UnescapeDataString(_api.Handler.Requests[3].Uri.Query), StringComparison.Ordinal);
        var add = Assert.Single(Writes);
        Assert.EndsWith("/AddAppComponents", add.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains(SiteMapId, add.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_subarea_brings_its_table_into_the_app_first()
    {
        RespondSiteMap().Respond(HttpStatusCode.OK, ProjectTable()).Respond(HttpStatusCode.NoContent).Respond(HttpStatusCode.NoContent);

        var change = await Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Table, "cts_project"), new SiteMapPosition { Before = "account" }, preview: false, Ct);

        Assert.Equal(SiteMapAction.Change, change.Action);
        Assert.Equal("cts_project", change.AddedTable);
        Assert.False(change.HadDraft);
        Assert.Equal([HttpMethod.Post, HttpMethod.Patch], Writes.Select(r => r.Method));
        var group = new SiteMapDocument(SavedXml()).Read([], false)[0].Entries![0];
        Assert.Equal(["cts_project", "account"], group.Entries!.Select(s => s.Id));
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task A_table_that_the_site_map_opens_already_is_pointed_out()
    {
        RespondSiteMap(held: [TableId]).Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", id: TableId))).Respond(HttpStatusCode.NoContent);

        var change = await Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Table, "account", "account_2"), new SiteMapPosition { Into = "more" }, preview: false, Ct);

        Assert.Null(change.AddedTable);
        Assert.Single(Writes);
        Assert.Equal("The site map opens table 'account' already, with: account.", Assert.Single(_notices));
    }

    [Fact]
    public async Task An_entry_that_exists_is_left_as_it_is_and_the_differences_are_named()
    {
        RespondSiteMap();
        RespondLanguages().Respond(HttpStatusCode.OK, ProjectTable());

        var change = await Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Table, "cts_project", "account", "Customers"), new SiteMapPosition { Into = "more" }, preview: false, Ct);

        Assert.Equal(SiteMapAction.None, change.Action);
        Assert.Equal(["target", "title", "group"], change.Differences);
        Assert.Null(change.AddedTable);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task A_second_run_changes_nothing()
    {
        RespondSiteMap(held: [TableId]);
        RespondLanguages().Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", id: TableId)));

        var change = await Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Table, "account", "account", "Accounts"), new SiteMapPosition { Into = "People" }, preview: false, Ct);

        Assert.Equal(SiteMapAction.None, change.Action);
        Assert.Empty(change.Differences);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task An_existing_subarea_still_brings_a_missing_table_into_the_app()
    {
        RespondSiteMap().Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", id: TableId))).Respond(HttpStatusCode.NoContent);

        var change = await Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Table, "account", "account"), new SiteMapPosition { Into = "people" }, preview: false, Ct);

        Assert.Equal(SiteMapAction.Change, change.Action);
        Assert.Empty(change.Entries);
        Assert.Equal("account", change.AddedTable);
        Assert.EndsWith("/AddAppComponents", Assert.Single(Writes).Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_id_of_another_level_is_taken()
    {
        RespondSiteMap();
        RespondLanguages();

        var error = await Assert.ThrowsAsync<SchemaConflictException>(() => Service().AddAsync(
            "cts_sales", Entry(SiteMapEntryKind.Group, "account", "Accounts"), new SiteMapPosition { Into = "sales" }, preview: false, Ct));

        Assert.Contains("subarea 'account'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_builds_on_the_draft()
    {
        RespondSiteMap(draft: Xml.Replace("more", "draft", StringComparison.Ordinal), managed: true).Respond(HttpStatusCode.NoContent);

        var change = await Service().MoveAsync("cts_sales", ["draft"], new SiteMapPosition { Before = "people" }, preview: false, Ct);

        Assert.True(change.HadDraft);
        Assert.Equal(["draft", "people"], new SiteMapDocument(SavedXml()).Read([], false)[0].Entries!.Select(g => g.Id));
        Assert.Contains("managed solution", Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Entries_hidden_by_a_condition_survive_a_change()
    {
        const string Hidden = """<SubArea Id="copilot"><IsVisible settings="s" /></SubArea>""";
        var complete = Xml.Replace("</Group><Group", $"{Hidden}</Group><Group", StringComparison.Ordinal);
        RespondApp(hasSiteMap: true)
            .Respond(HttpStatusCode.OK, Page(SiteMapJson(Xml)))
            .Respond(HttpStatusCode.OK, SiteMapJson(complete))
            .Respond(HttpStatusCode.NoContent);

        var change = await Service().MoveAsync("cts_sales", ["more"], new SiteMapPosition { Before = "people" }, preview: false, Ct);

        Assert.False(change.HadDraft);
        Assert.Contains(Hidden, SavedXml(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_that_lacks_hidden_entries_is_not_changed()
    {
        RespondSiteMap(published: """<SiteMap><Area Id="a"><IsVisible settings="s" /></Area></SiteMap>""", draft: Xml);

        var error = await Assert.ThrowsAsync<SchemaConflictException>(
            () => Service().MoveAsync("cts_sales", ["more"], new SiteMapPosition { Before = "people" }, preview: true, Ct));

        Assert.Contains("dv publish --app cts_sales", error.Message, StringComparison.Ordinal);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Set_title_changes_only_what_differs()
    {
        RespondSiteMap();
        RespondLanguages().Respond(HttpStatusCode.NoContent);

        var change = await Service().SetTitleAsync("cts_sales", "account", LabelText.Parse("Accounts|1031=Firmen"), preview: false, Ct);

        Assert.Equal("subarea 'account'", Assert.Single(change.Entries).ToString());
        Assert.Contains("""<Title LCID="1033" Title="Accounts" /><Title LCID="1031" Title="Firmen" />""", SavedXml(), StringComparison.Ordinal);

        RespondSiteMap();
        RespondLanguages();
        Assert.Equal(SiteMapAction.None, (await Service().SetTitleAsync("cts_sales", "account", LabelText.Of("Accounts"), preview: false, Ct)).Action);
    }

    [Fact]
    public async Task Remove_refuses_to_drop_contents_or_the_last_subarea()
    {
        RespondSiteMap();
        var notEmpty = await Assert.ThrowsAsync<SchemaConflictException>(() => Service().RemoveAsync("cts_sales", "people", withContents: false, preview: false, Ct));
        Assert.Contains("it holds subarea 'account'", notEmpty.Message, StringComparison.Ordinal);

        RespondSiteMap();
        var last = await Assert.ThrowsAsync<SchemaConflictException>(() => Service().RemoveAsync("cts_sales", "people", withContents: true, preview: false, Ct));
        Assert.Contains("no subarea", last.Message, StringComparison.Ordinal);
        Assert.Empty(Writes);
    }

    [Fact]
    public async Task Remove_drops_an_empty_group_and_ignores_an_unknown_entry()
    {
        RespondSiteMap().Respond(HttpStatusCode.NoContent);
        Assert.Equal("group 'more'", Assert.Single((await Service().RemoveAsync("cts_sales", "more", withContents: false, preview: false, Ct)).Entries).ToString());
        Assert.DoesNotContain("more", SavedXml(), StringComparison.Ordinal);

        RespondSiteMap();
        Assert.Equal(SiteMapAction.None, (await Service().RemoveAsync("cts_sales", "gone", withContents: false, preview: false, Ct)).Action);
    }

    [Fact]
    public async Task An_app_without_a_site_map_is_an_error_that_names_the_command()
    {
        RespondApp(hasSiteMap: false);

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().GetAsync("cts_sales", false, Ct));

        Assert.Contains("dv app sitemap create", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SiteMapTargetKind.Dashboard, "20000000-0000-0000-0000-000000000009", "Dashboard '20000000-0000-0000-0000-000000000009' does not exist")]
    [InlineData(SiteMapTargetKind.WebResource, "cts_/gone.html", "Web resource 'cts_/gone.html' does not exist")]
    public async Task What_a_subarea_opens_has_to_exist(SiteMapTargetKind kind, string value, string message)
    {
        RespondSiteMap();
        RespondLanguages().Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().AddAsync(
            "cts_sales", Subarea(kind, value, title: "Start"), new SiteMapPosition { Into = "more" }, preview: false, Ct));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Empty(Writes);
    }

    [Theory]
    [InlineData("contoso.com/help")]
    [InlineData("/main.aspx?pagetype=control")]
    [InlineData("javascript:alert(1)")]
    public async Task An_address_has_to_be_complete(string url)
    {
        RespondSiteMap();
        RespondLanguages();

        await Assert.ThrowsAsync<InputException>(() => Service().AddAsync(
            "cts_sales", Subarea(SiteMapTargetKind.Url, url, title: "Help"), new SiteMapPosition { Into = "more" }, preview: false, Ct));
    }

    [Fact]
    public async Task Invalid_entries_and_places_are_refused_before_any_request()
    {
        var into = new SiteMapPosition { Into = "more" };
        List<Func<Task>> calls =
        [
            () => Service().AddAsync("cts_sales", Entry(SiteMapEntryKind.Group, "a-b", "Title"), into, false, Ct),
            () => Service().AddAsync("cts_sales", Entry(SiteMapEntryKind.Group, "ab"), into, false, Ct),
            () => Service().AddAsync("cts_sales", Entry(SiteMapEntryKind.Subarea, "ab", "Title"), into, false, Ct),
            () => Service().AddAsync("cts_sales", Subarea(SiteMapTargetKind.Url, "https://contoso.com"), into, false, Ct),
            () => Service().AddAsync("cts_sales", Entry(SiteMapEntryKind.Group, "ab", "Title"), into with { Before = "people" }, false, Ct),
            () => Service().MoveAsync("cts_sales", ["account"], new SiteMapPosition(), false, Ct),
            () => Service().MoveAsync("cts_sales", [], into, false, Ct),
        ];

        foreach (var call in calls)
        {
            await Assert.ThrowsAsync<InputException>(call);
        }

        Assert.Empty(_api.Handler.Requests);
    }
}
