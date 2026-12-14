using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class ColumnCommandTests : IDisposable
{
    private const string ColumnId = "66666666-6666-6666-6666-666666666666";

    private readonly DvHarness _dv = new();

    public ColumnCommandTests() => CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();

    public void Dispose() => _dv.Dispose();

    private static string[] Add(string kind, params string[] options) =>
        ["column", "add", kind, "--table", "cts_project", "--schema-name", "cts_field", "--display-name", "Field|1031=Feld", .. options];

    private void RespondAttributeCreated() =>
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page())
            .RespondCreated("Attributes", ColumnId);

    [Fact]
    public async Task Add_text_writes_the_column_as_json()
    {
        RespondAttributeCreated();

        var json = (await _dv.RunOkAsync([.. Add("text", "--max-length", "250", "--required", "recommended", "--description", "A field"), "--json"])).Json();

        Assert.True(json.GetProperty("created").GetBoolean());
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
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
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page(Table("contact", custom: false)))
            .Respond(HttpStatusCode.OK, $$"""{ "AttributeId": "{{ColumnId}}" }""");

        var json = (await _dv.RunOkAsync([.. Add("polymorphic", "--target", "account", "--target", "contact"), "--json"])).Json();

        Assert.Equal("polymorphic", json.GetProperty("column").GetProperty("kind").GetString());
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
