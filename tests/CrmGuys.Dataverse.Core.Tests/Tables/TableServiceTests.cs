using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Tables;

public sealed class TableServiceTests : IDisposable
{
    private const string TableId = "33333333-3333-3333-3333-333333333333";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string TableJson(string logicalName = "cts_project", bool custom = true, string id = TableId) =>
        $$"""
        { "LogicalName": "{{logicalName}}", "SchemaName": "{{logicalName}}", "EntitySetName": "{{logicalName}}s", "MetadataId": "{{id}}",
          "PrimaryIdAttribute": "{{logicalName}}id", "PrimaryNameAttribute": "{{logicalName}}name", "IsCustomEntity": {{(custom ? "true" : "false")}} }
        """;

    internal static string Page(params string[] items) => $$"""{ "value": [ {{string.Join(", ", items)}} ] }""";

    private static NewTable Project() =>
        new("cts_project", LabelText.Parse("Project|1031=Projekt"), LabelText.Parse("Projects|1031=Projekte"), LabelText.Parse("Name|1031=Name"));

    [Fact]
    public async Task Create_posts_the_table_with_its_primary_column_into_the_solution()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.NoContent, configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/EntityDefinitions({TableId})"))
            .Respond(HttpStatusCode.OK, TableJson());

        var change = await new TableService(_api.CreateClient()).CreateAsync(
            Project() with { Description = LabelText.Of("Projects of customers"), Ownership = TableOwnership.Organization, HasNotes = true },
            SchemaFixtures.Context(),
            Ct);

        Assert.True(change.Created);
        Assert.False(change.AddedToSolution);
        Assert.Equal("contoso_core", change.Solution);
        Assert.Equal("cts_projects", change.Component.EntitySetName);
        Assert.Contains("$filter=LogicalName eq 'cts_project'", Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.Query), StringComparison.Ordinal);

        var post = _api.Handler.Requests[1];
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.EndsWith("/EntityDefinitions", post.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", post.Header("MSCRM.SolutionUniqueName"));
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal("Microsoft.Dynamics.CRM.EntityMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("cts_project", body.GetProperty("SchemaName").GetString());
        Assert.Equal("OrganizationOwned", body.GetProperty("OwnershipType").GetString());
        Assert.True(body.GetProperty("HasNotes").GetBoolean());
        Assert.False(body.GetProperty("HasActivities").GetBoolean());
        Assert.Equal(["Project", "Projekt"], Labels(body.GetProperty("DisplayName")));
        Assert.Equal(["Projects", "Projekte"], Labels(body.GetProperty("DisplayCollectionName")));
        Assert.Equal(["Projects of customers"], Labels(body.GetProperty("Description")));

        var primary = Assert.Single(body.GetProperty("Attributes").EnumerateArray());
        Assert.Equal("Microsoft.Dynamics.CRM.StringAttributeMetadata", primary.GetProperty("@odata.type").GetString());
        Assert.True(primary.GetProperty("IsPrimaryName").GetBoolean());
        Assert.Equal("cts_projectname", primary.GetProperty("SchemaName").GetString());
        Assert.Equal(100, primary.GetProperty("MaxLength").GetInt32());
        Assert.Equal("None", primary.GetProperty("RequiredLevel").GetProperty("Value").GetString());

        Assert.EndsWith($"EntityDefinitions({TableId})", _api.Handler.Requests[2].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_leaves_an_existing_table_unchanged_and_adds_it_to_the_solution()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, """{ "id": "44444444-4444-4444-4444-444444444444" }""");

        var change = await new TableService(_api.CreateClient()).CreateAsync(Project(), SchemaFixtures.Context(), Ct);

        Assert.False(change.Created);
        Assert.True(change.AddedToSolution);
        Assert.Equal(3, _api.Handler.Requests.Count);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query);
        Assert.Contains($"objectid eq {TableId} and componenttype eq 1", query, StringComparison.Ordinal);
        Assert.DoesNotContain("rootcomponentbehavior", query, StringComparison.Ordinal);
        var add = JsonDocument.Parse(_api.Handler.Requests[2].Body!).RootElement;
        Assert.EndsWith("/AddSolutionComponent", _api.Handler.Requests[2].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(TableId, add.GetProperty("ComponentId").GetString());
        Assert.Equal(1, add.GetProperty("ComponentType").GetInt32());
        Assert.Equal("contoso_core", add.GetProperty("SolutionUniqueName").GetString());
        Assert.True(add.GetProperty("DoNotIncludeSubcomponents").GetBoolean());
        Assert.False(add.GetProperty("AddRequiredComponents").GetBoolean());
    }

    [Fact]
    public async Task Create_of_a_table_already_in_the_solution_changes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson()))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }"""));

        var change = await new TableService(_api.CreateClient()).CreateAsync(Project(), SchemaFixtures.Context(), Ct);

        Assert.False(change.Created);
        Assert.False(change.AddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Theory]
    [InlineData("cts_Project")]
    [InlineData("fab_project")]
    public async Task Create_refuses_invalid_schema_names_without_sending_anything(string schemaName)
    {
        var service = new TableService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(Project() with { SchemaName = schemaName }, SchemaFixtures.Context(), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4001)]
    public async Task Create_refuses_an_invalid_primary_column_length(int length)
    {
        var service = new TableService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(Project() with { PrimaryColumnMaxLength = length }, SchemaFixtures.Context(), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Create_refuses_labels_without_the_base_language()
    {
        var service = new TableService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(
            Project() with { DisplayName = LabelText.Parse("Projekt") },
            SchemaFixtures.Context(defaultLanguage: 1031),
            Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Create_uses_a_given_primary_column_schema_name()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.NoContent, configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/EntityDefinitions({TableId})"))
            .Respond(HttpStatusCode.OK, TableJson());

        await new TableService(_api.CreateClient()).CreateAsync(
            Project() with { PrimaryColumnSchemaName = "cts_title", PrimaryColumnMaxLength = 200 }, SchemaFixtures.Context(), Ct);

        var primary = JsonDocument.Parse(_api.Handler.Requests[1].Body!).RootElement.GetProperty("Attributes")[0];
        Assert.Equal("cts_title", primary.GetProperty("SchemaName").GetString());
        Assert.Equal(200, primary.GetProperty("MaxLength").GetInt32());
    }

    [Fact]
    public async Task Delete_removes_a_custom_table_by_metadata_id()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableJson())).Respond(HttpStatusCode.NoContent);

        var deleted = await new TableService(_api.CreateClient()).DeleteAsync("cts_project", Ct);

        Assert.Equal("cts_project", deleted!.LogicalName);
        Assert.Equal(HttpMethod.Delete, _api.Handler.Requests[1].Method);
        Assert.EndsWith($"EntityDefinitions({TableId})", _api.Handler.Requests[1].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_of_a_missing_table_does_nothing()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page());

        Assert.Null(await new TableService(_api.CreateClient()).DeleteAsync("cts_project", Ct));
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Delete_refuses_a_system_table()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableJson("account", custom: false)));

        await Assert.ThrowsAsync<InputException>(() => new TableService(_api.CreateClient()).DeleteAsync("account", Ct));
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Get_fails_for_a_missing_table()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page());

        var ex = await Assert.ThrowsAsync<DataverseException>(() => new TableService(_api.CreateClient()).GetAsync("cts_missing", Ct));

        Assert.Contains("'cts_missing' does not exist", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_lists_every_column_with_the_column_it_belongs_to()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson()))
            .Respond(HttpStatusCode.OK, $$"""
                {
                  "LogicalName": "cts_project", "SchemaName": "cts_project", "EntitySetName": "cts_projects", "MetadataId": "{{TableId}}",
                  "PrimaryIdAttribute": "cts_projectid", "PrimaryNameAttribute": "cts_projectname", "IsCustomEntity": true,
                  "OwnershipType": "UserOwned",
                  "DisplayName": { "UserLocalizedLabel": { "Label": "Project", "LanguageCode": 1033 } },
                  "DisplayCollectionName": { "UserLocalizedLabel": null },
                  "Attributes": [
                    { "LogicalName": "cts_projectname", "SchemaName": "cts_projectname", "AttributeTypeName": { "Value": "StringType" },
                      "DisplayName": { "UserLocalizedLabel": { "Label": "Name", "LanguageCode": 1033 } }, "RequiredLevel": { "Value": "None" },
                      "IsCustomAttribute": true, "IsValidForCreate": true, "IsValidForUpdate": true, "AttributeOf": null },
                    { "LogicalName": "cts_customeridname", "SchemaName": "cts_customeridName", "AttributeTypeName": { "Value": "StringType" },
                      "DisplayName": { "UserLocalizedLabel": null }, "RequiredLevel": { "Value": "None" },
                      "IsCustomAttribute": true, "IsValidForCreate": false, "IsValidForUpdate": false, "AttributeOf": "cts_customerid" },
                    { "LogicalName": "cts_customerid", "SchemaName": "cts_customerid", "AttributeTypeName": { "Value": "CustomerType" },
                      "DisplayName": { "UserLocalizedLabel": { "Label": "Customer", "LanguageCode": 1033 } }, "RequiredLevel": { "Value": "ApplicationRequired" },
                      "IsCustomAttribute": true, "IsValidForCreate": null, "IsValidForUpdate": true, "AttributeOf": null }
                  ]
                }
                """);

        var metadata = await new TableService(_api.CreateClient()).GetMetadataAsync("cts_project", null, allLanguages: false, Ct);

        Assert.Equal("Project", metadata.DisplayName);
        Assert.Null(metadata.PluralName);
        Assert.Null(metadata.Description);
        Assert.Null(metadata.DisplayNames);
        Assert.Null(metadata.PluralNames);
        Assert.Null(metadata.Descriptions);
        Assert.Equal("UserOwned", metadata.Ownership);
        Assert.Equal(["cts_customerid", "cts_customeridname", "cts_projectname"], metadata.Columns.Select(c => c.LogicalName));
        var customer = metadata.Columns[0];
        Assert.Equal(("Customer", "Customer", "ApplicationRequired"), (customer.Type, customer.DisplayName, customer.RequiredLevel));
        Assert.Equal((true, false, true, null), (customer.IsCustom, customer.IsValidForCreate, customer.IsValidForUpdate, customer.AttributeOf));
        Assert.Null(customer.DisplayNames);
        Assert.Null(customer.Descriptions);
        Assert.Equal("cts_customerid", metadata.Columns[1].AttributeOf);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query);
        Assert.Contains("$expand=Attributes($select=", query, StringComparison.Ordinal);
        Assert.DoesNotContain("$filter", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_has_labels_and_descriptions_in_every_language_and_the_column_flags()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson("account", custom: false)))
            .Respond(HttpStatusCode.OK, $$"""
                {
                  "LogicalName": "account", "SchemaName": "Account", "EntitySetName": "accounts", "MetadataId": "{{TableId}}",
                  "PrimaryIdAttribute": "accountid", "PrimaryNameAttribute": "name", "IsCustomEntity": false, "OwnershipType": "UserOwned",
                  "DisplayName": {
                    "LocalizedLabels": [ { "Label": "Firma", "LanguageCode": 1031 }, { "Label": "Account", "LanguageCode": 1033 } ],
                    "UserLocalizedLabel": { "Label": "Firma", "LanguageCode": 1031 } },
                  "DisplayCollectionName": {
                    "LocalizedLabels": [ { "Label": "Accounts", "LanguageCode": 1033 }, { "Label": "Firmen", "LanguageCode": 1031 } ],
                    "UserLocalizedLabel": { "Label": "Firmen", "LanguageCode": 1031 } },
                  "Description": {
                    "LocalizedLabels": [ { "Label": "Ein Unternehmen.", "LanguageCode": 1031 } ],
                    "UserLocalizedLabel": { "Label": "Ein Unternehmen.", "LanguageCode": 1031 } },
                  "Attributes": [
                    { "LogicalName": "createdon", "SchemaName": "CreatedOn", "AttributeTypeName": { "Value": "DateTimeType" },
                      "DisplayName": {
                        "LocalizedLabels": [
                          { "Label": "Created On", "LanguageCode": 1033, "IsManaged": true },
                          { "Label": "Erstellt am", "LanguageCode": 1031, "IsManaged": true } ],
                        "UserLocalizedLabel": { "Label": "Erstellt am", "LanguageCode": 1031 } },
                      "Description": {
                        "LocalizedLabels": [ { "Label": "When the record was created.", "LanguageCode": 1033 } ],
                        "UserLocalizedLabel": null },
                      "RequiredLevel": { "Value": "None" }, "IsCustomAttribute": false, "IsValidForCreate": false, "IsValidForUpdate": false,
                      "AttributeOf": null, "IsManaged": true,
                      "IsCustomizable": { "Value": true, "CanBeChanged": false, "ManagedPropertyLogicalName": "iscustomizable" },
                      "IsRenameable": { "Value": false, "CanBeChanged": false, "ManagedPropertyLogicalName": "isrenameable" } }
                  ]
                }
                """);

        var metadata = await new TableService(_api.CreateClient()).GetMetadataAsync("account", null, allLanguages: true, Ct);

        Assert.Equal("Firma", metadata.DisplayName);
        Assert.Equal([new(1031, "Firma"), new(1033, "Account")], metadata.DisplayNames);
        Assert.Equal([new(1031, "Firmen"), new(1033, "Accounts")], metadata.PluralNames);
        Assert.Equal("Ein Unternehmen.", metadata.Description);
        Assert.Equal([new(1031, "Ein Unternehmen.")], metadata.Descriptions);
        var column = Assert.Single(metadata.Columns);
        Assert.Equal("Erstellt am", column.DisplayName);
        Assert.Equal([new(1031, "Erstellt am"), new(1033, "Created On")], column.DisplayNames);
        Assert.Null(column.Description);
        Assert.Equal([new(1033, "When the record was created.")], column.Descriptions);
        Assert.True(column.IsManaged);
        Assert.True(column.IsCustomizable);
        Assert.False(column.IsRenameable);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query);
        Assert.Contains("Description", query, StringComparison.Ordinal);
        Assert.Contains("IsRenameable", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_reads_only_the_named_columns()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson()))
            .Respond(HttpStatusCode.OK, MetadataWith("cts_code", "cts_customerid"));

        var metadata = await new TableService(_api.CreateClient()).GetMetadataAsync("cts_project", ["cts_customerid", "CTS_Code", "cts_code"], allLanguages: false, Ct);

        Assert.Equal(["cts_code", "cts_customerid"], metadata.Columns.Select(c => c.LogicalName));
        var query = Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query);
        Assert.Contains(";$filter=LogicalName eq 'cts_customerid' or LogicalName eq 'cts_code')", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_fails_for_a_column_the_table_does_not_have()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableJson()))
            .Respond(HttpStatusCode.OK, MetadataWith("cts_code"));

        var ex = await Assert.ThrowsAsync<DataverseException>(
            () => new TableService(_api.CreateClient()).GetMetadataAsync("cts_project", ["cts_code", "cts_missing"], allLanguages: false, Ct));

        Assert.Contains("Table 'cts_project' has no column 'cts_missing'", ex.Message, StringComparison.Ordinal);
    }

    private static string MetadataWith(params string[] columns) =>
        $$"""
        {
          "LogicalName": "cts_project", "SchemaName": "cts_project", "EntitySetName": "cts_projects", "MetadataId": "{{TableId}}",
          "PrimaryIdAttribute": "cts_projectid", "PrimaryNameAttribute": "cts_projectname", "IsCustomEntity": true,
          "Attributes": [ {{string.Join(", ", columns.Select(c => $$"""{ "LogicalName": "{{c}}", "SchemaName": "{{c}}" }"""))}} ]
        }
        """;

    private static string?[] Labels(JsonElement label) =>
        [.. label.GetProperty("LocalizedLabels").EnumerateArray().OrderBy(l => l.GetProperty("LanguageCode").GetInt32() == 1033 ? 0 : 1).Select(l => l.GetProperty("Label").GetString())];
}
