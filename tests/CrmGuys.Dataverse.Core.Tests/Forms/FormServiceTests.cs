using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Forms;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Core.Tests.Forms;

public sealed class FormServiceTests : IDisposable
{
    private const string MainForm = "10000000-0000-0000-0000-000000000001";
    private const string QuickForm = "10000000-0000-0000-0000-000000000002";
    private const string OldForm = "10000000-0000-0000-0000-000000000003";
    private const string Script = "cts_/scripts/account.js";
    private const string EmptyXml = """<form><tabs><tab name="general"><control id="name" datafieldname="name" /></tab></tabs></form>""";

    private const string Account = """{ "value": [ { "LogicalName": "account", "SchemaName": "Account", "EntitySetName": "accounts", "MetadataId": "33333333-3333-3333-3333-333333333333", "PrimaryIdAttribute": "accountid", "PrimaryNameAttribute": "name", "IsCustomEntity": false } ] }""";

    private static readonly FormHandler OnLoad = new(FormEvent.OnLoad, "Contoso.Account.onLoad");

    private readonly WebApiHarness _api = new();
    private readonly List<string> _notices = [];

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Form(string id, string name, int type = 2, bool active = true, bool managed = false) =>
        Record(("formid", id), ("name", name), ("type", type), ("formactivationstate", active ? 1 : 0), ("ismanaged", managed));

    private static string Xml(string formXml) => Record(("formid", MainForm), ("formxml", formXml));

    private static string WebResource(string name = Script, int type = 3) => Page(Record(("name", name), ("webresourcetype", type)));

    private static string WithScript(string handlers = "") =>
        EmptyXml.Replace(
            "</form>",
            $$"""<formLibraries><Library name="{{Script}}" libraryUniqueId="{1}" /></formLibraries>{{handlers}}</form>""",
            StringComparison.Ordinal);

    private static string WithHandler() => WithScript(
        $"""<events><event name="onload"><Handlers><Handler functionName="Contoso.Account.onLoad" libraryName="{Script}" handlerUniqueId="2" enabled="true" passExecutionContext="true" /></Handlers></event></events>""");

    private FormService Service() => new(_api.CreateClient()) { Notice = _notices.Add };

    private FakeHttpHandler RespondForm(string unpublished, string? published = null, bool managed = false) => _api.Handler
        .Respond(HttpStatusCode.OK, Account)
        .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Information", managed: managed), Form(QuickForm, "Quick", type: 7)))
        .Respond(HttpStatusCode.OK, Xml(published ?? unpublished))
        .Respond(HttpStatusCode.OK, Xml(unpublished));

    private XElement SavedForm()
    {
        var request = _api.Handler.Requests[^1];
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.EndsWith($"/systemforms({MainForm})", request.Uri.AbsolutePath, StringComparison.Ordinal);
        var body = JsonDocument.Parse(request.Body!).RootElement;
        Assert.Equal("formxml", Assert.Single(body.EnumerateObject()).Name);
        return XElement.Parse(body.GetProperty("formxml").GetString()!);
    }

    [Fact]
    public async Task Add_library_builds_on_the_unpublished_form_and_saves_it()
    {
        var draft = EmptyXml.Replace("general", "changed", StringComparison.Ordinal);
        RespondForm(draft, EmptyXml).Respond(HttpStatusCode.OK, WebResource()).Respond(HttpStatusCode.NoContent);

        var change = await Service().AddLibraryAsync("Account", "information", Script.ToUpperInvariant(), first: false, preview: false, Ct);

        Assert.Equal(new Form(Guid.Parse(MainForm), "Information", FormType.Main, "account", false), change.Form);
        Assert.Equal(Script, change.Library);
        Assert.Null(change.Handler);
        Assert.Equal([FormChangeAction.AddLibrary], change.Changes);
        Assert.Empty(change.Differences);
        Assert.True(change.HadDraft);
        var saved = SavedForm();
        Assert.Equal("changed", (string?)saved.Descendants("tab").Single().Attribute("name"));
        Assert.Equal(Script, (string?)saved.Descendants("Library").Single().Attribute("name"));
        Assert.Equal(
            [
                "/api/data/v9.2/systemforms/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=formid,name,type,formactivationstate,ismanaged&$filter=objecttypecode eq 'account' and (type eq 2 or type eq 7)",
                $"/api/data/v9.2/systemforms({MainForm})?$select=formxml",
                $"/api/data/v9.2/systemforms({MainForm})/Microsoft.Dynamics.CRM.RetrieveUnpublished()?$select=formxml",
                $"/api/data/v9.2/webresourceset?$select=name,webresourcetype&$filter=name eq '{Script.ToUpperInvariant()}'",
                $"/api/data/v9.2/systemforms({MainForm})",
            ],
            _api.Handler.Requests.Skip(1).Select(r => Uri.UnescapeDataString(r.Uri.PathAndQuery)));
        Assert.Empty(_notices);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "position")]
    public async Task Add_library_leaves_a_script_that_is_there_where_it_is(bool first, string differences)
    {
        RespondForm(WithScript().Replace("<Library ", """<Library name="cts_/a.js" libraryUniqueId="{0}" /><Library """, StringComparison.Ordinal));

        var change = await Service().AddLibraryAsync("account", "Information", Script, first, preview: false, Ct);

        Assert.Empty(change.Changes);
        Assert.Equal(differences, string.Join(',', change.Differences));
        Assert.False(change.HadDraft);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task Add_library_can_put_the_script_first()
    {
        RespondForm(WithScript()).Respond(HttpStatusCode.OK, WebResource("cts_/lib/xrmquery.js")).Respond(HttpStatusCode.NoContent);

        await Service().AddLibraryAsync("account", "Information", "cts_/lib/xrmquery.js", first: true, preview: false, Ct);

        Assert.Equal(["cts_/lib/xrmquery.js", Script], SavedForm().Descendants("Library").Select(l => (string?)l.Attribute("name")));
    }

    [Fact]
    public async Task Add_handler_adds_a_missing_script_too()
    {
        RespondForm(EmptyXml).Respond(HttpStatusCode.OK, WebResource()).Respond(HttpStatusCode.NoContent);

        var change = await Service().AddHandlerAsync(
            "account", MainForm, Script, new FormHandler(FormEvent.OnChange, "Contoso.Account.onNameChange") { Column = "Name", PassExecutionContext = false }, preview: false, Ct);

        Assert.Equal([FormChangeAction.AddLibrary, FormChangeAction.AddHandler], change.Changes);
        var saved = SavedForm();
        Assert.Single(saved.Descendants("Library"));
        Assert.Equal("name", (string?)saved.Descendants("event").Single().Attribute("attribute"));
        Assert.Equal("false", (string?)saved.Descendants("Handler").Single().Attribute("passExecutionContext"));
    }

    [Fact]
    public async Task Add_handler_changes_nothing_the_second_time()
    {
        RespondForm(WithHandler());

        var change = await Service().AddHandlerAsync("account", "Information", Script, OnLoad with { Parameters = "5" }, preview: false, Ct);

        Assert.Empty(change.Changes);
        Assert.Equal(["parameters"], change.Differences);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task A_preview_writes_nothing()
    {
        RespondForm(EmptyXml, managed: true).Respond(HttpStatusCode.OK, WebResource());

        var change = await Service().AddHandlerAsync("account", "Information", Script, OnLoad, preview: true, Ct);

        Assert.Equal([FormChangeAction.AddLibrary, FormChangeAction.AddHandler], change.Changes);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method != HttpMethod.Get);
        Assert.Contains("managed solution", Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FormEvent.OnChange, null, null)]
    [InlineData(FormEvent.OnLoad, "name", null)]
    [InlineData(FormEvent.TabStateChange, null, null)]
    [InlineData(FormEvent.OnSave, null, "general")]
    public async Task A_handler_names_a_column_or_tab_only_for_its_event(FormEvent formEvent, string? column, string? tab)
    {
        var handler = new FormHandler(formEvent, "f") { Column = column, Tab = tab };

        await Assert.ThrowsAsync<InputException>(() => Service().AddHandlerAsync("account", "Information", Script, handler, preview: false, Ct));
        await Assert.ThrowsAsync<InputException>(() => Service().RemoveHandlerAsync("account", "Information", Script, handler, preview: false, Ct));

        Assert.Empty(_api.Handler.Requests);
    }

    [Theory]
    [InlineData("Contoso.onLoad()")]
    [InlineData("Contoso onLoad")]
    [InlineData("Contoso..onLoad")]
    [InlineData("")]
    public async Task Add_handler_refuses_what_is_no_function_name(string function)
    {
        await Assert.ThrowsAsync<InputException>(() => Service().AddHandlerAsync("account", "Information", Script, OnLoad with { Function = function }, preview: false, Ct));

        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Add_handler_needs_the_column_and_the_tab_on_the_form()
    {
        RespondForm(WithScript());
        var column = await Assert.ThrowsAsync<DataverseException>(() => Service().AddHandlerAsync(
            "account", "Information", Script, new FormHandler(FormEvent.OnChange, "f") { Column = "nmae" }, preview: false, Ct));
        Assert.Contains("'nmae' is not on main form 'Information'", column.Message, StringComparison.Ordinal);

        RespondForm(WithScript());
        var tab = await Assert.ThrowsAsync<DataverseException>(() => Service().AddHandlerAsync(
            "account", "Information", Script, new FormHandler(FormEvent.TabStateChange, "f") { Tab = "details" }, preview: false, Ct));
        Assert.Contains("Its tabs are: general.", tab.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_web_resource_must_exist_and_be_a_script()
    {
        RespondForm(EmptyXml).Respond(HttpStatusCode.OK, Page());
        var missing = await Assert.ThrowsAsync<DataverseException>(() => Service().AddLibraryAsync("account", "Information", Script, first: false, preview: false, Ct));
        Assert.Contains("dv webresource deploy", missing.Message, StringComparison.Ordinal);

        RespondForm(EmptyXml).Respond(HttpStatusCode.OK, WebResource("cts_/style.css", type: 2));
        await Assert.ThrowsAsync<InputException>(() => Service().AddLibraryAsync("account", "Information", "cts_/style.css", first: false, preview: false, Ct));
    }

    [Fact]
    public async Task Remove_library_fails_while_its_functions_are_called()
    {
        RespondForm(WithHandler());

        var error = await Assert.ThrowsAsync<SchemaConflictException>(() => Service().RemoveLibraryAsync("account", "Information", Script, preview: false, Ct));

        Assert.Contains("Contoso.Account.onLoad (onload)", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task Remove_handler_and_library_save_the_form_without_them()
    {
        RespondForm(WithHandler()).Respond(HttpStatusCode.NoContent);
        var handler = await Service().RemoveHandlerAsync("account", "Information", Script, OnLoad, preview: false, Ct);
        Assert.Equal([FormChangeAction.RemoveHandler], handler.Changes);
        Assert.Empty(SavedForm().Descendants("events"));

        RespondForm(WithScript(), EmptyXml).Respond(HttpStatusCode.NoContent);
        var library = await Service().RemoveLibraryAsync("account", "Information", Script, preview: false, Ct);
        Assert.Equal([FormChangeAction.RemoveLibrary], library.Changes);
        Assert.True(library.HadDraft);
        Assert.Equal(EmptyXml, SavedForm().ToString(SaveOptions.DisableFormatting));
    }

    [Fact]
    public async Task Removing_what_is_not_there_changes_nothing()
    {
        RespondForm(EmptyXml);
        Assert.Empty((await Service().RemoveHandlerAsync("account", "Information", Script, OnLoad, preview: false, Ct)).Changes);

        RespondForm(EmptyXml);
        Assert.Empty((await Service().RemoveLibraryAsync("account", "Information", Script, preview: false, Ct)).Changes);

        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method != HttpMethod.Get);
    }

    [Fact]
    public async Task A_name_prefers_the_active_form()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, Page(Form(OldForm, "Information", active: false), Form(MainForm, "Information")))
            .Respond(HttpStatusCode.OK, Xml(WithScript()))
            .Respond(HttpStatusCode.OK, Xml(WithScript()));

        var change = await Service().AddLibraryAsync("account", "Information", Script, first: false, preview: false, Ct);

        Assert.Equal(Guid.Parse(MainForm), change.Form.Id);
    }

    [Fact]
    public async Task A_name_of_several_forms_is_refused_with_their_ids()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, Page(Form(MainForm, "Information"), Form(QuickForm, "Information", type: 7)));

        var error = await Assert.ThrowsAsync<InputException>(() => Service().AddLibraryAsync("account", "Information", Script, first: false, preview: false, Ct));

        Assert.Contains($"{MainForm} (main), {QuickForm} (quick create)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_form_is_reported_with_the_forms_of_the_table()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, Page(Form(QuickForm, "Quick", type: 7), Form(MainForm, "Information")));
        var form = await Assert.ThrowsAsync<DataverseException>(() => Service().AddLibraryAsync("account", OldForm, Script, first: false, preview: false, Ct));
        Assert.Contains("Its forms are: 'Information' (main), 'Quick' (quick create).", form.Message, StringComparison.Ordinal);

        _api.Handler.Respond(HttpStatusCode.OK, Page());
        var table = await Assert.ThrowsAsync<DataverseException>(() => Service().AddLibraryAsync("acount", "Information", Script, first: false, preview: false, Ct));
        Assert.Contains("Table 'acount' does not exist", table.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_that_is_no_xml_is_refused()
    {
        RespondForm("<form>");

        await Assert.ThrowsAsync<SchemaConflictException>(() => Service().AddLibraryAsync("account", "Information", Script, first: false, preview: false, Ct));
    }
}
