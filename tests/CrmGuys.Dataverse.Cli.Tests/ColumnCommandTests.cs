using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class ColumnCommandTests : IDisposable
{
    private const string ColumnId = "66666666-6666-6666-6666-666666666666";
    private const string AccountId = "77777777-7777-7777-7777-777777777777";
    private const string ContactId = "88888888-8888-8888-8888-888888888888";
    private static readonly string InSolution = Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }""");

    private readonly DvHarness _dv = new();

    public ColumnCommandTests() => CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();

    public void Dispose() => _dv.Dispose();

    private static string[] Add(string kind, params string[] options) =>
        ["column", "add", kind, "--table", "cts_project", "--schema-name", "cts_field", "--display-name", "Field|1031=Feld", .. options];

    private void RespondAttributeCreated() =>
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, InSolution)
            .RespondCreated("Attributes", ColumnId);

    private void RespondLookupWithShells() =>
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false, id: AccountId)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}")
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}")
            .RespondCreated("RelationshipDefinitions", ColumnId)
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "cts_field", "SchemaName": "cts_field", "MetadataId": "{{ColumnId}}", "AttributeTypeName": { "Value": "LookupType" } }"""));

    [Fact]
    public async Task Add_text_writes_the_column_as_json()
    {
        RespondAttributeCreated();

        var json = (await _dv.RunOkAsync([.. Add("text", "--max-length", "250", "--required", "recommended", "--description", "A field"), "--json"])).Json();

        Assert.True(json.GetProperty("created").GetBoolean());
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
        Assert.Equal(0, json.GetProperty("tablesAddedToSolution").GetArrayLength());
        var column = json.GetProperty("column");
        Assert.Equal("cts_project", column.GetProperty("table").GetString());
        Assert.Equal("cts_field", column.GetProperty("logicalName").GetString());
        Assert.Equal("text", column.GetProperty("kind").GetString());
        Assert.Equal(ColumnId, column.GetProperty("metadataId").GetString());
        var body = JsonDocument.Parse(_dv.Http.Requests[^1].Body!).RootElement;
        Assert.Equal(250, body.GetProperty("MaxLength").GetInt32());
        Assert.Equal("Recommended", body.GetProperty("RequiredLevel").GetProperty("Value").GetString());
        Assert.Equal("A field", body.GetProperty("Description").GetProperty("LocalizedLabels")[0].GetProperty("Label").GetString());
    }

    [Fact]
    public async Task Add_lookup_lists_the_tables_it_added_as_shells()
    {
        RespondLookupWithShells();

        var json = (await _dv.RunOkAsync([.. Add("lookup", "--target", "account"), "--json"])).Json();

        Assert.Equal(["cts_project", "account"], json.GetProperty("tablesAddedToSolution").EnumerateArray().Select(t => t.GetString()));
        var shells = _dv.Http.Requests.Where(r => r.Uri.AbsolutePath.EndsWith("/AddSolutionComponent", StringComparison.Ordinal)).ToList();
        Assert.Equal([TableId, AccountId], shells.Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("ComponentId").GetString()));
        Assert.All(shells, r => Assert.Equal(0, JsonDocument.Parse(r.Body!).RootElement.GetProperty("IncludedComponentSettingsValues").GetArrayLength()));
    }

    [Fact]
    public async Task Add_lookup_says_which_tables_it_added_as_shells()
    {
        RespondLookupWithShells();

        var output = (await _dv.RunOkAsync(Add("lookup", "--target", "account"))).Output;

        Assert.Equal(
            [
                "Added table 'cts_project' to solution 'contoso_core' as a shell, without its columns, forms, views or properties.",
                "Added table 'account' to solution 'contoso_core' as a shell, without its columns, forms, views or properties.",
                "Created lookup column 'cts_field' on table 'cts_project' in solution 'contoso_core'.",
            ],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task Add_choice_takes_one_option_per_occurrence()
    {
        RespondAttributeCreated();

        await _dv.RunOkAsync(Add("choice", "--option", "Open|1031=Offen", "--option", "Closed|1031=Geschlossen"));

        var options = JsonDocument.Parse(_dv.Http.Requests[^1].Body!).RootElement.GetProperty("OptionSet").GetProperty("Options");
        Assert.Equal([123450000, 123450001], options.EnumerateArray().Select(o => o.GetProperty("Value").GetInt32()));
    }

    [Fact]
    public async Task Add_boolean_needs_both_labels()
    {
        var result = await _dv.RunAsync(Add("boolean", "--true-label", "Yes"));

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--false-label", result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Add_polymorphic_takes_one_target_per_occurrence()
    {
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false, id: AccountId)))
            .Respond(HttpStatusCode.OK, Page(Table("contact", custom: false, id: ContactId)))
            .Respond(HttpStatusCode.OK, InSolution)
            .Respond(HttpStatusCode.OK, InSolution)
            .Respond(HttpStatusCode.OK, InSolution)
            .Respond(HttpStatusCode.OK, $$"""{ "AttributeId": "{{ColumnId}}" }""");

        var json = (await _dv.RunOkAsync([.. Add("polymorphic", "--target", "account", "--target", "contact"), "--json"])).Json();

        Assert.Equal("polymorphic", json.GetProperty("column").GetProperty("kind").GetString());
        Assert.Equal(0, json.GetProperty("tablesAddedToSolution").GetArrayLength());
        Assert.EndsWith("/CreatePolymorphicLookupAttribute", _dv.Http.Requests[^1].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_existing_column_of_another_type_is_a_conflict()
    {
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "cts_field", "SchemaName": "cts_field", "MetadataId": "{{ColumnId}}", "AttributeTypeName": { "Value": "MemoType" } }"""));

        var result = await _dv.RunAsync([.. Add("text"), "--json"]);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("conflict", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Theory]
    [InlineData("text", "--required", "always")]
    [InlineData("text", "--max-length", "long")]
    [InlineData("choice", "--option", "Open|Offen")]
    public async Task Invalid_options_are_usage_errors(string kind, string option, string value)
    {
        var result = await _dv.RunAsync([.. Add(kind, option, value), "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    private static string Definition(string german, bool logical = false) =>
        $$"""
        {
          "@odata.type": "#Microsoft.Dynamics.CRM.DateTimeAttributeMetadata",
          "LogicalName": "createdon", "MetadataId": "{{ColumnId}}", "IsLogical": {{(logical ? "true" : "false")}},
          "IsRenameable": { "Value": true },
          "DisplayName": { "LocalizedLabels": [ { "Label": "Created On", "LanguageCode": 1033 }, { "Label": "{{german}}", "LanguageCode": 1031 } ] },
          "Description": { "LocalizedLabels": [] }
        }
        """;

    private static string[] Update(params string[] options) =>
        ["column", "update", "--table", "cts_project", "--column", "createdon", "--language", "1031", .. options];

    private void RespondColumn(string german, string after, bool logical = false) =>
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "createdon", "SchemaName": "CreatedOn", "MetadataId": "{{ColumnId}}", "AttributeTypeName": { "Value": "DateTimeType" } }"""))
            .Respond(HttpStatusCode.OK, Definition(german))
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.OK, Definition(after, logical));

    [Fact]
    public async Task Update_changes_a_label_and_says_how_to_publish()
    {
        RespondColumn("Created On", "Erstellt am");
        _dv.Http.Respond(HttpStatusCode.OK, Page()).Respond(HttpStatusCode.OK, Page()).Respond(HttpStatusCode.OK, "{}").Respond(HttpStatusCode.OK, "{}");

        var output = (await _dv.RunOkAsync(Update("--display-name", "Erstellt am"))).Output;

        Assert.Equal(
            """
            Changed the display name (1031) of column 'createdon' on table 'cts_project'.
            Added table 'cts_project' to solution 'contoso_core' as a shell, without its columns, forms, views or properties.
            Added column 'createdon' on table 'cts_project' to solution 'contoso_core'.
            Apps show the new labels once the table is published: dv publish --table cts_project
            """,
            output.Trim().ReplaceLineEndings("\n"));
        var put = Assert.Single(_dv.Http.Requests, r => r.Method == HttpMethod.Put);
        Assert.Equal("true", put.Header("MSCRM.MergeLabels"));
    }

    [Fact]
    public async Task Update_writes_the_result_as_json()
    {
        RespondColumn("Created On", "Erstellt am");
        _dv.Http.Respond(HttpStatusCode.OK, InSolution);

        var json = (await _dv.RunOkAsync([.. Update("--display-name", "Erstellt am|1033=Created On"), "--json"])).Json();

        Assert.Equal("cts_project", json.GetProperty("table").GetString());
        Assert.Equal("createdon", json.GetProperty("column").GetString());
        Assert.Equal("Erstellt am", json.GetProperty("displayName").GetProperty("1031").GetString());
        Assert.Equal("Created On", json.GetProperty("displayName").GetProperty("1033").GetString());
        Assert.False(json.TryGetProperty("description", out _));
        Assert.False(json.GetProperty("addedToSolution").GetBoolean());
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
    }

    [Fact]
    public async Task Update_reports_a_change_that_Dataverse_ignored()
    {
        RespondColumn("Besitzer (Team)", "Besitzer (Team)", logical: true);

        var result = await _dv.RunAsync([.. Update("--display-name", "Team"), "--json"]);

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("notApplied", error.GetProperty("kind").GetString());
        Assert.Equal("createdon", error.GetProperty("column").GetString());
        Assert.Equal(1031, error.GetProperty("labels").GetProperty("displayName")[0].GetInt32());
        Assert.True(error.GetProperty("isLogical").GetBoolean());
        Assert.DoesNotContain(_dv.Http.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Update_needs_a_label()
    {
        var result = await _dv.RunAsync([.. Update(), "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("memo")]
    [InlineData("integer")]
    [InlineData("decimal")]
    [InlineData("boolean")]
    [InlineData("date")]
    [InlineData("datetime")]
    [InlineData("choice")]
    [InlineData("multichoice")]
    [InlineData("lookup")]
    [InlineData("customer")]
    [InlineData("polymorphic")]
    [InlineData("image")]
    public async Task Every_column_type_has_help(string kind)
    {
        var result = await _dv.RunOkAsync("column", "add", kind, "--help");

        Assert.Contains("--schema-name", result.Output, StringComparison.Ordinal);
        Assert.Contains("--solution", result.Output, StringComparison.Ordinal);
    }
}
