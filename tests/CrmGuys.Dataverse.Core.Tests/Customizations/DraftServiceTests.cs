using System.Net;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Core.Tests.Customizations;

public sealed class DraftServiceTests : IDisposable
{
    private const string MainForm = "10000000-0000-0000-0000-000000000001";
    private const string QuickForm = "10000000-0000-0000-0000-000000000002";
    private const string ActiveView = "20000000-0000-0000-0000-000000000001";
    private const string Chart = "30000000-0000-0000-0000-000000000001";
    private const string WebResourceId = "88888888-8888-8888-8888-888888888888";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Form(string id, string name, string formXml) =>
        Record(("formid", id), ("name", name), ("objecttypecode", "account"), ("formxml", formXml));

    private static string View(string fetchXml, string layoutXml = "<grid />") =>
        Record(("savedqueryid", ActiveView), ("name", "Active Accounts"), ("returnedtypecode", "account"), ("fetchxml", fetchXml), ("layoutxml", layoutXml));

    private static string FormXml(params (string Text, int Language)[] labels) =>
        $"""<form><tabs><tab name="general"><labels>{string.Concat(labels.Select(l => $"""<label description="{l.Text}" languagecode="{l.Language}" />"""))}</labels></tab></tabs></form>""";

    private DraftService Service() => new(_api.CreateClient());

    [Fact]
    public async Task List_compares_the_published_and_unpublished_forms_views_and_charts_of_the_table()
    {
        var chart = Record(("savedqueryvisualizationid", Chart), ("name", "Accounts by Owner"), ("primaryentitytypecode", "account"), ("datadescription", "<datadefinition />"), ("presentationdescription", null));
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Main", FormXml(("General", 1033))), Form(QuickForm, "Quick", "<form />")))
            .Respond(HttpStatusCode.OK, Page(Form(QuickForm, "Quick", "<form />"), Form(MainForm, "Main", FormXml(("Overview", 1033)))))
            .Respond(HttpStatusCode.OK, Page(View("<fetch />")))
            .Respond(HttpStatusCode.OK, Page(View("<fetch top=\"5\" />", "<grid jump=\"name\" />")))
            .Respond(HttpStatusCode.OK, Page(chart))
            .Respond(HttpStatusCode.OK, Page(chart));

        var drafts = await Service().ListAsync("Account", Ct);

        Assert.Equal(
            [$"Form {MainForm} Main account formxml", $"View {ActiveView} Active Accounts account fetchxml,layoutxml"],
            drafts.Select(d => $"{d.Kind} {d.Id} {d.Name} {d.Table} {string.Join(',', d.Changed)}"));
        var paths = _api.Handler.Requests.Select(r => Uri.UnescapeDataString(r.Uri.PathAndQuery)).ToList();
        Assert.Equal(
            [
                "/api/data/v9.2/systemforms?$select=formid,name,objecttypecode,formxml&$filter=objecttypecode eq 'account'",
                "/api/data/v9.2/systemforms/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=formid,name,objecttypecode,formxml&$filter=objecttypecode eq 'account'",
                "/api/data/v9.2/savedqueries?$select=savedqueryid,name,returnedtypecode,fetchxml,layoutxml&$filter=returnedtypecode eq 'account'",
                "/api/data/v9.2/savedqueries/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=savedqueryid,name,returnedtypecode,fetchxml,layoutxml&$filter=returnedtypecode eq 'account'",
                "/api/data/v9.2/savedqueryvisualizations?$select=savedqueryvisualizationid,name,primaryentitytypecode,datadescription,presentationdescription&$filter=primaryentitytypecode eq 'account'",
                "/api/data/v9.2/savedqueryvisualizations/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=savedqueryvisualizationid,name,primaryentitytypecode,datadescription,presentationdescription&$filter=primaryentitytypecode eq 'account'",
            ],
            paths);
    }

    [Fact]
    public async Task List_orders_drafts_of_one_kind_by_name()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "b", "<form />"), Form(QuickForm, "A", "<form />")))
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "b", "<form x=\"1\" />"), Form(QuickForm, "A", "<form x=\"1\" />")));
        for (var i = 0; i < 4; i++)
        {
            _api.Handler.Respond(HttpStatusCode.OK, Page());
        }

        var drafts = await Service().ListAsync("account", Ct);

        Assert.Equal(["A", "b"], drafts.Select(d => d.Name));
    }

    [Fact]
    public async Task Get_reads_one_record_both_ways()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Record(("webresourceid", WebResourceId), ("name", "cts_/main.js"), ("content", "YQ==")))
            .Respond(HttpStatusCode.OK, Record(("webresourceid", WebResourceId), ("name", "cts_/main.js"), ("content", "Yg==")));

        var draft = await Service().GetAsync("webresource", Guid.Parse(WebResourceId), Ct);

        Assert.NotNull(draft);
        Assert.Equal(DraftKind.WebResource, draft.Kind);
        Assert.Equal("cts_/main.js", draft.Name);
        Assert.Null(draft.Table);
        Assert.Equal(["content"], draft.Changed);
        Assert.Equal(
            [
                $"/api/data/v9.2/webresourceset({WebResourceId})?$select=webresourceid,name,content",
                $"/api/data/v9.2/webresourceset({WebResourceId})/Microsoft.Dynamics.CRM.RetrieveUnpublished()?$select=webresourceid,name,content",
            ],
            _api.Handler.Requests.Select(r => Uri.UnescapeDataString(r.Uri.PathAndQuery)));
    }

    [Fact]
    public async Task Get_finds_no_draft_when_both_versions_are_the_same()
    {
        _api.Handler.RespondNoWebResourceDraft(WebResourceId);

        Assert.Null(await Service().GetAsync("webresource", Guid.Parse(WebResourceId), Ct));
    }

    [Fact]
    public async Task Get_of_a_missing_record_fails()
    {
        _api.Handler.Respond(HttpStatusCode.NotFound, """{ "error": { "code": "0x80040217", "message": "systemform With Id = 1 Does Not Exist" } }""");

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().GetAsync("systemform", Guid.Parse(MainForm), Ct));

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
    }

    [Fact]
    public async Task Get_of_a_table_without_drafts_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service().GetAsync("account", Guid.Parse(MainForm), Ct));

        Assert.Empty(_api.Handler.Requests);
    }

    [Theory]
    [InlineData("systemform", true)]
    [InlineData("SavedQuery", true)]
    [InlineData("savedqueryvisualization", true)]
    [InlineData("webresource", true)]
    [InlineData("userquery", false)]
    [InlineData("account", false)]
    public void Only_forms_views_charts_and_web_resources_have_drafts(string table, bool expected) =>
        Assert.Equal(expected, DraftService.HasDrafts(table));

    [Fact]
    public void Form_labels_in_languages_the_published_read_leaves_out_are_ignored()
    {
        var published = FormXml(("Allgemein", 1031));
        var unpublished = FormXml(("General", 1033), ("Allgemein", 1031), ("Generale", 1040));

        Assert.True(DraftService.SameFormXml(published, unpublished));
    }

    [Fact]
    public void A_changed_label_in_the_shown_language_is_a_draft()
    {
        Assert.False(DraftService.SameFormXml(FormXml(("Allgemein", 1031)), FormXml(("General", 1033), ("Übersicht", 1031))));
    }

    [Fact]
    public void A_label_shown_in_a_fallback_language_compares_with_that_language()
    {
        // the second tab has no German label, so the published read shows its English one
        const string Published =
            """<form><tabs><tab><labels><label description="Allgemein" languagecode="1031" /></labels></tab><tab><labels><label description="Notes" languagecode="1033" /></labels></tab></tabs></form>""";
        const string Unpublished =
            """<form><tabs><tab><labels><label description="General" languagecode="1033" /><label description="Allgemein" languagecode="1031" /></labels></tab><tab><labels><label description="Notes" languagecode="1033" /></labels></tab></tabs></form>""";

        Assert.True(DraftService.SameFormXml(Published, Unpublished));
    }

    [Fact]
    public void A_changed_form_structure_is_a_draft()
    {
        var published = FormXml(("Allgemein", 1031));
        var unpublished = published.Replace("</tabs>", """<tab name="notes" /></tabs>""", StringComparison.Ordinal);

        Assert.False(DraftService.SameFormXml(published, unpublished));
    }

    [Fact]
    public void Form_xml_that_does_not_parse_is_compared_as_text()
    {
        Assert.True(DraftService.SameFormXml("<form", "<form"));
        Assert.False(DraftService.SameFormXml("<form", "<form>"));
    }
}
