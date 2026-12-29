using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Apps;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Core.Tests.Apps;

public sealed class AppServiceTests : IDisposable
{
    private const string AppId = "30000000-0000-0000-0000-000000000001";
    private const string VersionId = "30000000-0000-0000-0000-000000000002";
    private const string ProjectTableId = "40000000-0000-0000-0000-000000000001";

    private static readonly Guid OpenView = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid ClosedView = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid AllView = Guid.Parse("20000000-0000-0000-0000-000000000003");
    private static readonly Guid MainForm = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid QuickForm = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private readonly WebApiHarness _api = new();
    private readonly List<string> _notices = [];

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AppService Service() => new(_api.CreateClient()) { Notice = _notices.Add };

    private static string App(string uniqueName = "cts_sales", bool managed = false) => Record(
        ("appmoduleid", AppId), ("appmoduleidunique", VersionId), ("uniquename", uniqueName), ("name", "Sales"), ("ismanaged", managed));

    private static string View(Guid id, string name, int type = 0, int state = 0) => Record(
        ("savedqueryid", id), ("name", name), ("returnedtypecode", "cts_project"), ("querytype", type), ("statecode", state));

    private static string Form(Guid id, string name, int type = 2, int state = 1, string table = "cts_project") => Record(
        ("formid", id), ("name", name), ("objecttypecode", table), ("type", type), ("formactivationstate", state));

    private FakeHttpHandler RespondApp(string app, params object[] held) => _api.Handler
        .Respond(HttpStatusCode.OK, Page(app))
        .Respond(HttpStatusCode.OK, Page([.. held.Select(id => Record(("objectid", id)))]));

    private static string ProjectTable() => Page(TableServiceTests.TableJson("cts_project", id: ProjectTableId));

    private IEnumerable<RecordedRequest> Posts => _api.Handler.Requests.Where(r => r.Method == HttpMethod.Post);

    [Fact]
    public async Task First_view_of_a_table_hides_the_active_ones_of_the_same_type()
    {
        RespondApp(App(), ProjectTableId)
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects")))
            .Respond(HttpStatusCode.OK, ProjectTable())
            .Respond(HttpStatusCode.OK, Page(
                View(OpenView, "Open Projects"),
                View(ClosedView, "Closed Projects"),
                View(AllView, "All Projects"),
                View(Guid.NewGuid(), "Deactivated", state: 1),
                View(Guid.NewGuid(), "Lookup", type: 64)))
            .Respond(HttpStatusCode.NoContent);

        var change = await Service().AddComponentsAsync("CTS_Sales", [OpenView, OpenView], [], preview: false, Ct);

        Assert.Equal(new App(Guid.Parse(AppId), "cts_sales", "Sales", false), change.App);
        Assert.Equal([new AppComponent(AppComponentKind.View, OpenView, "Open Projects", "cts_project")], change.Added);
        Assert.Equal(["All Projects", "Closed Projects"], change.Hidden.Select(c => c.Name));
        Assert.Empty(change.Unchanged);
        Assert.Empty(change.MissingTables);
        Assert.Empty(_notices);
        Assert.Contains("RetrieveUnpublishedMultiple()", _api.Handler.Requests[0].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains($"_appmoduleidunique_value eq {VersionId}", Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query), StringComparison.Ordinal);
        var add = Assert.Single(Posts);
        Assert.EndsWith("/AddAppComponents", add.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(
            $$"""{"AppId":"{{AppId}}","Components":[{"@odata.type":"Microsoft.Dynamics.CRM.savedquery","savedqueryid":"{{OpenView}}"}]}""",
            add.Body);
    }

    [Fact]
    public async Task View_next_to_selected_ones_hides_nothing()
    {
        RespondApp(App(), ProjectTableId, ClosedView)
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects")))
            .Respond(HttpStatusCode.OK, ProjectTable())
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects"), View(ClosedView, "Closed Projects"), View(AllView, "All Projects")))
            .Respond(HttpStatusCode.NoContent);

        var change = await Service().AddComponentsAsync("cts_sales", [OpenView], [], preview: false, Ct);

        Assert.Single(change.Added);
        Assert.Empty(change.Hidden);
    }

    [Fact]
    public async Task Views_and_forms_go_into_one_request_and_forms_are_compared_by_type()
    {
        var otherMain = Guid.NewGuid();
        RespondApp(App(), ProjectTableId, OpenView, otherMain)
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects"), View(ClosedView, "Closed Projects")))
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Project"), Form(QuickForm, "Quick", type: 7)))
            .Respond(HttpStatusCode.OK, ProjectTable())
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects"), View(ClosedView, "Closed Projects")))
            .Respond(HttpStatusCode.OK, Page(
                Form(MainForm, "Project"),
                Form(otherMain, "Selected"),
                Form(Guid.NewGuid(), "Not selected"),
                Form(QuickForm, "Quick", type: 7),
                Form(Guid.NewGuid(), "Other quick", type: 7),
                Form(Guid.NewGuid(), "Deactivated quick", type: 7, state: 0)))
            .Respond(HttpStatusCode.NoContent);

        var change = await Service().AddComponentsAsync("cts_sales", [OpenView, ClosedView], [MainForm, QuickForm], preview: false, Ct);

        Assert.Equal([ClosedView, MainForm, QuickForm], change.Added.Select(c => c.Id));
        Assert.Equal([OpenView], change.Unchanged.Select(c => c.Id));
        Assert.Equal(["Other quick"], change.Hidden.Select(c => c.Name));
        var components = JsonDocument.Parse(Assert.Single(Posts).Body!).RootElement.GetProperty("Components").EnumerateArray().ToList();
        Assert.Equal(3, components.Count);
        Assert.Equal("Microsoft.Dynamics.CRM.systemform", components[1].GetProperty("@odata.type").GetString());
        Assert.Equal(MainForm, components[1].GetProperty("formid").GetGuid());
    }

    [Fact]
    public async Task Dashboard_is_compared_with_the_other_dashboards()
    {
        RespondApp(App())
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Sales", type: 0, table: "none")))
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Sales", type: 0, table: "none"), Form(QuickForm, "Service", type: 0, table: "none")))
            .Respond(HttpStatusCode.NoContent);

        var change = await Service().AddComponentsAsync("cts_sales", [], [MainForm], preview: false, Ct);

        Assert.Null(Assert.Single(change.Added).Table);
        Assert.Equal(["Service"], change.Hidden.Select(c => c.Name));
        Assert.Empty(change.MissingTables);
    }

    [Fact]
    public async Task Second_run_changes_nothing()
    {
        RespondApp(App(managed: true), ProjectTableId, OpenView).Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects")));

        var change = await Service().AddComponentsAsync("cts_sales", [OpenView], [], preview: false, Ct);

        Assert.Empty(change.Added);
        Assert.Equal([OpenView], change.Unchanged.Select(c => c.Id));
        Assert.Empty(Posts);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Table_outside_the_app_is_reported_and_hides_nothing()
    {
        RespondApp(App(managed: true))
            .Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects")))
            .Respond(HttpStatusCode.OK, ProjectTable());

        var change = await Service().AddComponentsAsync("cts_sales", [OpenView], [], preview: true, Ct);

        Assert.Equal(["cts_project"], change.MissingTables);
        Assert.Empty(change.Hidden);
        Assert.Empty(Posts);
        Assert.Contains("belongs to a managed solution", Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_app_names_the_apps_there_are()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(App("cts_service"), App("cts_sales")));

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().AddComponentsAsync("cts_missing", [OpenView], [], preview: false, Ct));

        Assert.Contains("App 'cts_missing' does not exist", error.Message, StringComparison.Ordinal);
        Assert.EndsWith("Its apps are: cts_sales, cts_service.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_view_changes_nothing()
    {
        RespondApp(App()).Respond(HttpStatusCode.OK, Page(View(OpenView, "Open Projects")));

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().AddComponentsAsync("cts_sales", [OpenView, ClosedView], [], preview: false, Ct));

        Assert.Contains($"View '{ClosedView}' does not exist", error.Message, StringComparison.Ordinal);
        Assert.Empty(Posts);
    }

    [Fact]
    public async Task Nothing_to_add_is_an_input_error()
    {
        await Assert.ThrowsAsync<InputException>(() => Service().AddComponentsAsync("cts_sales", [], [], preview: false, Ct));

        Assert.Empty(_api.Handler.Requests);
    }
}
