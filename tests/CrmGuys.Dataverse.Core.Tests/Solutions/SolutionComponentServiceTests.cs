using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Solutions;

public sealed class SolutionComponentServiceTests : IDisposable
{
    private const string TableId = "33333333-3333-3333-3333-333333333333";
    private const string FormId = "66666666-6666-6666-6666-666666666666";
    private const string ViewId = "77777777-7777-7777-7777-777777777777";
    private const string WebResourceId = "88888888-8888-8888-8888-888888888888";
    private const string ColumnId = "55555555-5555-5555-5555-555555555555";
    private const string Added = """{ "id": "99999999-9999-9999-9999-999999999999" }""";
    private const string InSolution = """{ "value": [ { "solutioncomponentid": "99999999-9999-9999-9999-999999999999" } ] }""";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(params string[] items) => TableServiceTests.Page(items);

    private static string SolutionJson(bool managed = false) =>
        $$"""
        { "solutionid": "{{SchemaFixtures.SolutionId}}", "uniquename": "contoso_core", "friendlyname": "Contoso Core", "version": "1.0.0.0",
          "ismanaged": {{(managed ? "true" : "false")}},
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 } }
        """;

    private static string FormJson(string table = "account") =>
        $$"""{ "formid": "{{FormId}}", "name": "Information", "objecttypecode": "{{table}}" }""";

    private static string Account() => TableServiceTests.TableJson("account", custom: false, id: TableId);

    private static JsonElement Body(RecordedRequest request) => JsonDocument.Parse(request.Body!).RootElement;

    private SolutionComponentService Service() => new(_api.CreateClient());

    [Fact]
    public async Task Form_comes_with_its_table_as_a_shell()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(FormJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added)
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: false, Ct);

        Assert.Equal(new SolutionComponent(ComponentKind.Form, Guid.Parse(FormId), "Information", "account"), addition.Component);
        Assert.True(addition.AddedToSolution);
        Assert.True(addition.TableAddedToSolution);
        Assert.Equal("contoso_core", addition.Solution);
        var requests = _api.Handler.Requests;
        Assert.Contains($"$filter=formid eq {FormId}", Uri.UnescapeDataString(requests[1].Uri.Query), StringComparison.Ordinal);
        var formQuery = Uri.UnescapeDataString(requests[3].Uri.Query);
        Assert.Contains($"objectid eq {FormId} and componenttype eq 60", formQuery, StringComparison.Ordinal);
        Assert.Contains($"objectid eq {TableId} and componenttype eq 1 and rootcomponentbehavior eq 0", formQuery, StringComparison.Ordinal);

        var shell = Body(requests[5]);
        Assert.EndsWith("/AddSolutionComponent", requests[5].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(TableId, shell.GetProperty("ComponentId").GetString());
        Assert.Equal(1, shell.GetProperty("ComponentType").GetInt32());
        Assert.Equal("contoso_core", shell.GetProperty("SolutionUniqueName").GetString());
        Assert.False(shell.GetProperty("AddRequiredComponents").GetBoolean());
        Assert.True(shell.GetProperty("DoNotIncludeSubcomponents").GetBoolean());
        Assert.Equal(0, shell.GetProperty("IncludedComponentSettingsValues").GetArrayLength());

        var form = Body(requests[6]);
        Assert.Equal(FormId, form.GetProperty("ComponentId").GetString());
        Assert.Equal(60, form.GetProperty("ComponentType").GetInt32());
        Assert.False(form.GetProperty("AddRequiredComponents").GetBoolean());
        Assert.False(form.GetProperty("DoNotIncludeSubcomponents").GetBoolean());
        Assert.False(form.TryGetProperty("IncludedComponentSettingsValues", out _));
    }

    [Fact]
    public async Task Form_whose_table_is_in_the_solution_comes_alone()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(FormJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, InSolution)
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: true, Ct);

        Assert.True(addition.AddedToSolution);
        Assert.False(addition.TableAddedToSolution);
        var post = Assert.Single(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal(60, Body(post).GetProperty("ComponentType").GetInt32());
        Assert.True(Body(post).GetProperty("AddRequiredComponents").GetBoolean());
    }

    [Fact]
    public async Task Form_in_the_solution_already_changes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(FormJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, InSolution);

        var addition = await Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: false, Ct);

        Assert.False(addition.AddedToSolution);
        Assert.False(addition.TableAddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Dashboard_has_no_table_to_add()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(FormJson("none")))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: false, Ct);

        Assert.Null(addition.Component.Table);
        Assert.True(addition.AddedToSolution);
        Assert.DoesNotContain("rootcomponentbehavior", Uri.UnescapeDataString(_api.Handler.Requests[2].Uri.Query), StringComparison.Ordinal);
        Assert.Equal(60, Body(_api.Handler.Requests[3]).GetProperty("ComponentType").GetInt32());
    }

    [Fact]
    public async Task Managed_solution_is_refused_before_any_change()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(SolutionJson(managed: true)));

        var error = await Assert.ThrowsAsync<InputException>(() => Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: false, Ct));

        Assert.Contains("is managed", error.Message, StringComparison.Ordinal);
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Unknown_form_fails()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(SolutionJson())).Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().AddFormAsync("contoso_core", Guid.Parse(FormId), requiredComponents: false, Ct));

        Assert.Contains($"Form '{FormId}' does not exist", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task View_comes_with_its_table_as_a_shell()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "savedqueryid": "{{ViewId}}", "name": "Active Accounts", "returnedtypecode": "account" }"""))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added)
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddViewAsync("contoso_core", Guid.Parse(ViewId), requiredComponents: false, Ct);

        Assert.Equal(new SolutionComponent(ComponentKind.View, Guid.Parse(ViewId), "Active Accounts", "account"), addition.Component);
        Assert.True(addition.TableAddedToSolution);
        Assert.Contains($"$filter=savedqueryid eq {ViewId}", Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query), StringComparison.Ordinal);
        Assert.Equal(26, Body(_api.Handler.Requests[6]).GetProperty("ComponentType").GetInt32());
    }

    [Fact]
    public async Task Web_resource_is_found_by_name()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "webresourceid": "{{WebResourceId}}", "name": "cts_/scripts/main.js" }"""))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddWebResourceAsync("contoso_core", "cts_/scripts/main.js", requiredComponents: false, Ct);

        Assert.Equal(new SolutionComponent(ComponentKind.WebResource, Guid.Parse(WebResourceId), "cts_/scripts/main.js", null), addition.Component);
        Assert.Contains("$filter=name eq 'cts_/scripts/main.js'", Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query), StringComparison.Ordinal);
        var add = Body(_api.Handler.Requests[3]);
        Assert.Equal(61, add.GetProperty("ComponentType").GetInt32());
        Assert.Equal(WebResourceId, add.GetProperty("ComponentId").GetString());
    }

    [Fact]
    public async Task Table_is_added_as_a_shell()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddTableAsync("contoso_core", "Account", requiredComponents: false, Ct);

        Assert.Equal(new SolutionComponent(ComponentKind.Table, Guid.Parse(TableId), "account", null), addition.Component);
        Assert.True(addition.AddedToSolution);
        Assert.False(addition.TableAddedToSolution);
        var add = Body(_api.Handler.Requests[3]);
        Assert.Equal(1, add.GetProperty("ComponentType").GetInt32());
        Assert.True(add.GetProperty("DoNotIncludeSubcomponents").GetBoolean());
        Assert.Equal(0, add.GetProperty("IncludedComponentSettingsValues").GetArrayLength());
    }

    [Fact]
    public async Task Column_comes_with_its_table_as_a_shell()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "createdon", "MetadataId": "{{ColumnId}}" }"""))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added)
            .Respond(HttpStatusCode.OK, Added);

        var addition = await Service().AddColumnAsync("contoso_core", "Account", "CreatedOn", requiredComponents: false, Ct);

        Assert.Equal(new SolutionComponent(ComponentKind.Column, Guid.Parse(ColumnId), "createdon", "account"), addition.Component);
        Assert.True(addition.AddedToSolution);
        Assert.True(addition.TableAddedToSolution);
        var requests = _api.Handler.Requests;
        Assert.Equal($"/api/data/v9.2/EntityDefinitions({TableId})/Attributes", requests[2].Uri.AbsolutePath);
        Assert.Contains("$filter=LogicalName eq 'createdon'", Uri.UnescapeDataString(requests[2].Uri.Query), StringComparison.Ordinal);
        var columnQuery = Uri.UnescapeDataString(requests[3].Uri.Query);
        Assert.Contains($"objectid eq {ColumnId} and componenttype eq 2", columnQuery, StringComparison.Ordinal);
        Assert.Contains($"objectid eq {TableId} and componenttype eq 1 and rootcomponentbehavior eq 0", columnQuery, StringComparison.Ordinal);

        var shell = Body(requests[5]);
        Assert.Equal(TableId, shell.GetProperty("ComponentId").GetString());
        Assert.Equal(1, shell.GetProperty("ComponentType").GetInt32());
        Assert.Equal(0, shell.GetProperty("IncludedComponentSettingsValues").GetArrayLength());

        var add = Body(requests[6]);
        Assert.Equal(ColumnId, add.GetProperty("ComponentId").GetString());
        Assert.Equal(2, add.GetProperty("ComponentType").GetInt32());
        Assert.False(add.GetProperty("AddRequiredComponents").GetBoolean());
    }

    [Fact]
    public async Task Column_of_a_table_with_all_its_parts_changes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "createdon", "MetadataId": "{{ColumnId}}" }"""))
            .Respond(HttpStatusCode.OK, InSolution);

        var addition = await Service().AddColumnAsync("contoso_core", "account", "createdon", requiredComponents: false, Ct);

        Assert.False(addition.AddedToSolution);
        Assert.False(addition.TableAddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Unknown_column_fails()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().AddColumnAsync("contoso_core", "account", "cts_missing", requiredComponents: false, Ct));

        Assert.Contains("Table 'account' has no column 'cts_missing'", error.Message, StringComparison.Ordinal);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Table_in_the_solution_already_changes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(Account()))
            .Respond(HttpStatusCode.OK, InSolution);

        var addition = await Service().AddTableAsync("contoso_core", "account", requiredComponents: false, Ct);

        Assert.False(addition.AddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }
}
