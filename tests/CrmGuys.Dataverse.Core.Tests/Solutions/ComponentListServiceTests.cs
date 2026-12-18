using System.Globalization;
using System.Net;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Solutions;

public sealed class ComponentListServiceTests : IDisposable
{
    private const string TableRow = "10000000-0000-0000-0000-000000000001";
    private const string FormRow = "10000000-0000-0000-0000-000000000002";
    private const string ViewRow = "10000000-0000-0000-0000-000000000003";
    private const string DashboardRow = "10000000-0000-0000-0000-000000000004";
    private const string AppRow = "10000000-0000-0000-0000-000000000005";
    private const string SettingRow = "10000000-0000-0000-0000-000000000006";

    private const string TableId = "20000000-0000-0000-0000-000000000001";
    private const string FormId = "20000000-0000-0000-0000-000000000002";
    private const string ViewId = "20000000-0000-0000-0000-000000000003";
    private const string DashboardId = "20000000-0000-0000-0000-000000000004";
    private const string AppId = "20000000-0000-0000-0000-000000000005";
    private const string SettingId = "20000000-0000-0000-0000-000000000006";
    private const string ColumnId = "20000000-0000-0000-0000-000000000007";
    private const string KeyId = "20000000-0000-0000-0000-000000000008";
    private const string RelationshipId = "20000000-0000-0000-0000-000000000009";
    private const string ChoiceId = "20000000-0000-0000-0000-00000000000a";

    private const string SolutionJson =
        """
        { "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "contoso_core", "friendlyname": "Contoso Core", "version": "1.0.0.0",
          "ismanaged": false,
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 } }
        """;

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(params string[] items) => $$"""{ "value": [ {{string.Join(", ", items)}} ] }""";

    private static string Row(string row, int type, string objectId, int? behavior = null, string? root = null) =>
        $$"""
        { "solutioncomponentid": "{{row}}", "componenttype": {{type}}, "objectid": "{{objectId}}",
          "rootcomponentbehavior": {{behavior?.ToString(CultureInfo.InvariantCulture) ?? "null"}},
          "rootsolutioncomponentid": {{(root is null ? "null" : $"\"{root}\"")}} }
        """;

    private static string Label(string text) => $$"""{ "UserLocalizedLabel": { "Label": "{{text}}", "LanguageCode": 1033 } }""";

    private static string Part(string logicalName, string id, string? label = null) =>
        $$"""{ "LogicalName": "{{logicalName}}", "MetadataId": "{{id}}", "DisplayName": {{(label is null ? "null" : Label(label))}} }""";

    private static string RecordTable(string logicalName, string entitySet, string primaryId, string? primaryName) =>
        $$"""
        { "LogicalName": "{{logicalName}}", "EntitySetName": "{{entitySet}}", "PrimaryIdAttribute": "{{primaryId}}",
          "PrimaryNameAttribute": {{(primaryName is null ? "null" : $"\"{primaryName}\"")}} }
        """;

    private static string Definition(int type, string table) => $$"""{ "solutioncomponenttype": {{type}}, "primaryentityname": "{{table}}" }""";

    private string Query(int index) => Uri.UnescapeDataString(_api.Handler.Requests[index].Uri.PathAndQuery);

    private ComponentListService Service() => new(_api.CreateClient());

    [Fact]
    public async Task Lists_a_table_with_its_forms_and_views_nested_and_its_behavior()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(
                Row(TableRow, 1, TableId, behavior: 2),
                Row(FormRow, 60, FormId, root: TableRow),
                Row(ViewRow, 26, ViewId, root: TableRow),
                Row(DashboardRow, 60, DashboardId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page(Part("account", TableId, "Account")))
            .Respond(HttpStatusCode.OK, Page(
                RecordTable("systemform", "systemforms", "formid", "name"),
                RecordTable("savedquery", "savedqueries", "savedqueryid", "name")))
            .Respond(HttpStatusCode.OK, Page(
                $$"""{ "formid": "{{FormId}}", "name": "Information" }""",
                $$"""{ "formid": "{{DashboardId}}", "name": "Sales Dashboard" }"""))
            .Respond(HttpStatusCode.OK, Page($$"""{ "savedqueryid": "{{ViewId}}", "name": "Active Accounts" }"""));

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        Assert.Equal("contoso_core", listing.Solution);
        Assert.Collection(
            listing.Components,
            table =>
            {
                Assert.Equal(new ListedComponent("table", 1, Guid.Parse(TableId), "account", "Account", TableBehavior.Shell), table with { Components = null });
                Assert.Equal(
                    new[]
                    {
                        new ListedComponent("view", 26, Guid.Parse(ViewId), "Active Accounts"),
                        new ListedComponent("form", 60, Guid.Parse(FormId), "Information"),
                    },
                    table.Components!);
            },
            dashboard => Assert.Equal(new ListedComponent("form", 60, Guid.Parse(DashboardId), "Sales Dashboard"), dashboard));
        Assert.Contains("_solutionid_value eq 22222222-2222-2222-2222-222222222222", Query(1), StringComparison.Ordinal);
        Assert.Contains($"EntityDefinitions?$select=LogicalName,MetadataId,DisplayName&$filter=MetadataId eq {TableId}", Query(2), StringComparison.Ordinal);
        Assert.Contains("$filter=LogicalName eq 'systemform' or LogicalName eq 'savedquery'", Query(3), StringComparison.Ordinal);
        Assert.Contains(
            $"systemforms?$select=formid,name&$filter=Microsoft.Dynamics.CRM.In(PropertyName='formid',PropertyValues=['{FormId}','{DashboardId}'])",
            Query(4),
            StringComparison.Ordinal);
        Assert.Contains(
            $"savedqueries?$select=savedqueryid,name&$filter=Microsoft.Dynamics.CRM.In(PropertyName='savedqueryid',PropertyValues=['{ViewId}'])",
            Query(5),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Names_columns_keys_relationships_and_choices_from_their_definitions()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(
                Row(TableRow, 1, TableId, behavior: 1),
                Row(FormRow, 2, ColumnId, root: TableRow),
                Row(ViewRow, 14, KeyId, root: TableRow),
                Row(DashboardRow, 10, RelationshipId, root: TableRow),
                Row(AppRow, 9, ChoiceId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page(Part("cts_project", TableId, "Project")))
            .Respond(HttpStatusCode.OK, Page(Part("cts_budget", ColumnId, "Budget")))
            .Respond(HttpStatusCode.OK, Page(Part("cts_code", KeyId, "Code")))
            .Respond(HttpStatusCode.OK, Page($$"""{ "SchemaName": "cts_project_account", "MetadataId": "{{RelationshipId}}" }"""))
            .Respond(HttpStatusCode.OK, $$"""{ "Name": "cts_phase", "MetadataId": "{{ChoiceId}}", "DisplayName": {{Label("Phase")}} }""");

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        var table = listing.Components[0];
        Assert.Equal(TableBehavior.WithoutSubcomponents, table.Behavior);
        Assert.Equal(
            new[]
            {
                new ListedComponent("column", 2, Guid.Parse(ColumnId), "cts_budget", "Budget"),
                new ListedComponent("relationship", 10, Guid.Parse(RelationshipId), "cts_project_account"),
                new ListedComponent("key", 14, Guid.Parse(KeyId), "cts_code", "Code"),
            },
            table.Components!);
        Assert.Equal(new ListedComponent("choice", 9, Guid.Parse(ChoiceId), "cts_phase", "Phase"), listing.Components[1]);
        Assert.Contains($"EntityDefinitions({TableId})/Attributes?$select=LogicalName,MetadataId,DisplayName&$filter=MetadataId eq {ColumnId}", Query(3), StringComparison.Ordinal);
        Assert.Contains($"EntityDefinitions({TableId})/Keys?", Query(4), StringComparison.Ordinal);
        Assert.Contains($"RelationshipDefinitions?$select=SchemaName,MetadataId&$filter=MetadataId eq {RelationshipId}", Query(5), StringComparison.Ordinal);
        Assert.EndsWith($"GlobalOptionSetDefinitions({ChoiceId})?$select=Name,DisplayName", Query(6), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_of_an_app_are_nested_below_it_and_named_by_their_definition()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 80, AppId, behavior: 0), Row(SettingRow, 10570, SettingId, behavior: 0, root: AppRow)))
            .Respond(HttpStatusCode.OK, Page(Definition(10570, "appsetting")))
            .Respond(HttpStatusCode.OK, Page(
                RecordTable("appmodule", "appmodules", "appmoduleid", "name"),
                RecordTable("appsetting", "appsettings", "appsettingid", "displayname")))
            .Respond(HttpStatusCode.OK, Page($$"""{ "appmoduleid": "{{AppId}}", "name": "Sales Hub" }"""))
            .Respond(HttpStatusCode.OK, Page($$"""{ "appsettingid": "{{SettingId}}", "settingdefinitionid": { "uniquename": "msdyn_enablecopilot" } }"""));

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        var app = Assert.Single(listing.Components);
        Assert.Equal("modelDrivenApp", app.Type);
        Assert.Equal("Sales Hub", app.Name);
        Assert.Null(app.Behavior);
        Assert.Equal(new ListedComponent("appsetting", 10570, Guid.Parse(SettingId), "msdyn_enablecopilot"), Assert.Single(app.Components!));
        Assert.Contains("solutioncomponentdefinitions?$select=solutioncomponenttype,primaryentityname&$filter=solutioncomponenttype eq 10570", Query(2), StringComparison.Ordinal);
        Assert.Contains("appsettings?$select=appsettingid&$expand=settingdefinitionid($select=uniquename)", Query(5), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Record_without_its_usual_name_is_named_by_the_next_column()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 10566, AppId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page(Definition(10566, "connectionreference")))
            .Respond(HttpStatusCode.OK, Page(RecordTable("connectionreference", "connectionreferences", "connectionreferenceid", "connectionreferencedisplayname")))
            .Respond(HttpStatusCode.OK, Page(
                $$"""{ "connectionreferenceid": "{{AppId}}", "connectionreferencedisplayname": null, "connectionreferencelogicalname": "cts_sharepoint" }"""));

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        Assert.Equal(new ListedComponent("connectionreference", 10566, Guid.Parse(AppId), "cts_sharepoint"), Assert.Single(listing.Components));
        Assert.Contains("$select=connectionreferenceid,connectionreferencedisplayname,connectionreferencelogicalname", Query(4), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Type_without_definition_is_listed_with_its_number_and_id()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 12345, AppId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page());

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        Assert.Equal(new ListedComponent(null, 12345, Guid.Parse(AppId), null), Assert.Single(listing.Components));
    }

    [Fact]
    public async Task Table_that_refuses_reading_leaves_its_components_unnamed()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 20, AppId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page(RecordTable("role", "roles", "roleid", "name")))
            .Respond(HttpStatusCode.Forbidden, """{ "error": { "code": "0x80040220", "message": "Principal user is missing prvReadRole privilege." } }""");

        var listing = await Service().ListAsync("contoso_core", null, Ct);

        Assert.Equal(new ListedComponent("role", 20, Guid.Parse(AppId), null), Assert.Single(listing.Components));
    }

    [Fact]
    public async Task Server_error_while_naming_fails_the_list()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 20, AppId, behavior: 0)))
            .Respond(HttpStatusCode.OK, Page(RecordTable("role", "roles", "roleid", "name")));
        for (var attempt = 0; attempt <= 5; attempt++)
        {
            _api.Handler.Respond(HttpStatusCode.InternalServerError, """{ "error": { "code": "0x80040216", "message": "An unexpected error occurred." } }""");
        }

        await Assert.ThrowsAsync<DataverseException>(() => _api.RunAsync(() => Service().ListAsync("contoso_core", null, Ct)));
    }

    [Fact]
    public async Task Type_filter_lists_flat_and_names_the_parent_of_each()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(
                Row(TableRow, 1, TableId, behavior: 2),
                Row(FormRow, 60, FormId, root: TableRow),
                Row(ViewRow, 26, ViewId, root: TableRow)))
            .Respond(HttpStatusCode.OK, Page(Part("account", TableId, "Account")))
            .Respond(HttpStatusCode.OK, Page(RecordTable("systemform", "systemforms", "formid", "name")))
            .Respond(HttpStatusCode.OK, Page($$"""{ "formid": "{{FormId}}", "name": "Information" }"""));

        var listing = await Service().ListAsync("contoso_core", "Form", Ct);

        var form = Assert.Single(listing.Components);
        Assert.Equal(
            new ListedComponent("form", 60, Guid.Parse(FormId), "Information", Parent: new ComponentParent("table", 1, Guid.Parse(TableId), "account")),
            form);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Uri.AbsolutePath.EndsWith("/savedqueries", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Type_filter_takes_a_number()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 80, AppId, behavior: 0), Row(SettingRow, 12345, SettingId, root: AppRow)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(RecordTable("appmodule", "appmodules", "appmoduleid", "name")))
            .Respond(HttpStatusCode.OK, Page($$"""{ "appmoduleid": "{{AppId}}", "name": "Sales Hub" }"""));

        var listing = await Service().ListAsync("contoso_core", "12345", Ct);

        var component = Assert.Single(listing.Components);
        Assert.Equal(12345, component.ComponentType);
        Assert.Equal(new ComponentParent("modelDrivenApp", 80, Guid.Parse(AppId), "Sales Hub"), component.Parent);
    }

    [Fact]
    public async Task Type_filter_finds_a_type_defined_in_the_environment()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page(Definition(10570, "appsetting")))
            .Respond(HttpStatusCode.OK, Page(Row(AppRow, 80, AppId, behavior: 0)));

        var listing = await Service().ListAsync("contoso_core", "AppSetting", Ct);

        Assert.Empty(listing.Components);
        Assert.Contains("$filter=primaryentityname eq 'appsetting'", Query(1), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_type_name_fails_before_reading_components()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson))
            .Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<InputException>(() => Service().ListAsync("contoso_core", "formx", Ct));

        Assert.StartsWith("'formx' is not a component type.", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, _api.Handler.Requests.Count);
    }
}
