using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class RecordCommandTests : IDisposable
{
    private const string RecordId = "99999999-9999-9999-9999-999999999999";

    private readonly DvHarness _dv = new();

    public RecordCommandTests() => CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Query_writes_table_count_and_records_as_json()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, """{ "value": [ { "@odata.etag": "W/\"1\"", "name": "Contoso", "revenue": 10.5 } ] }""");

        var json = (await _dv.RunOkAsync("record", "query", "--table", "account", "--select", "name, revenue", "--top", "10", "--json")).Json();

        Assert.Equal("account", json.GetProperty("table").GetString());
        Assert.Equal(1, json.GetProperty("count").GetInt32());
        Assert.Equal("Contoso", json.GetProperty("records")[0].GetProperty("name").GetString());
        Assert.Contains("$select=name,revenue", Uri.UnescapeDataString(_dv.Http.Requests[1].Uri.Query), StringComparison.Ordinal);
        Assert.Equal("odata.maxpagesize=10", _dv.Http.Requests[1].Header("Prefer"));
    }

    [Fact]
    public async Task The_text_output_shows_selected_columns_in_the_order_given()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, """{ "value": [ { "accountid": "a", "revenue": 1, "name": "Contoso" } ] }""");

        var output = (await _dv.RunOkAsync("record", "query", "--table", "account", "--select", "name,revenue")).Output;

        Assert.StartsWith("NAME     REVENUE  ACCOUNTID", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_writes_a_table_for_people_with_formatted_values()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, """
                { "value": [ { "@odata.etag": "W/\"1\"", "name": "Contoso", "statecode": 0, "statecode@OData.Community.Display.V1.FormattedValue": "Active", "parent": null } ] }
                """);

        var output = (await _dv.RunOkAsync("record", "query", "--table", "account", "--formatted-values")).Output;

        Assert.Contains("NAME     STATECODE  PARENT", output, StringComparison.Ordinal);
        Assert.Contains("Contoso  Active", output, StringComparison.Ordinal);
        Assert.DoesNotContain("etag", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Query_reads_fetchxml_from_a_file()
    {
        File.WriteAllText(Path.Combine(_dv.WorkingDirectory, "accounts.xml"), """<fetch top="5"><entity name="account" /></fetch>""");
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, """{ "value": [] }""");

        var result = await _dv.RunOkAsync("record", "query", "--fetchxml", "accounts.xml");

        Assert.Contains("No records.", result.Output, StringComparison.Ordinal);
        Assert.Contains("fetchXml=", _dv.Http.Requests[1].Uri.Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("record", "query")]
    [InlineData("record", "query", "--table", "account", "--fetchxml", "<fetch />")]
    [InlineData("record", "query", "--fetchxml", "<fetch />", "--top", "5")]
    [InlineData("record", "query", "--fetchxml", "missing.xml")]
    [InlineData("record", "create", "--table", "account")]
    [InlineData("record", "create", "--table", "account", "--data", "{ not json")]
    [InlineData("record", "update", "--table", "account", "--id", "not-a-guid", "--data", "{}")]
    public async Task Invalid_input_is_a_usage_error_before_any_request(params string[] args)
    {
        var result = await _dv.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Create_prints_the_id_of_the_record()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .RespondCreated("accounts", RecordId)
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .RespondCreated("accounts", RecordId);
        File.WriteAllText(Path.Combine(_dv.WorkingDirectory, "account.json"), """{ "name": "Fabrikam" }""");

        var text = await _dv.RunOkAsync("record", "create", "--table", "account", "--data", """{ "name": "Contoso" }""");
        var json = (await _dv.RunOkAsync("record", "create", "--table", "account", "--data-file", "account.json", "--json")).Json();

        Assert.Equal(RecordId, text.Output.Trim());
        Assert.Equal(RecordId, json.GetProperty("id").GetString());
        Assert.Equal("""{"name":"Fabrikam"}""", _dv.Http.Requests[3].Body);
    }

    [Fact]
    public async Task Update_patches_the_record()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("record", "update", "--table", "account", "--id", RecordId, "--data", """{ "name": "Contoso" }""", "--json")).Json();

        Assert.Equal(RecordId, json.GetProperty("id").GetString());
        Assert.Equal(HttpMethod.Patch, _dv.Http.Requests[1].Method);
    }

    [Fact]
    public async Task An_error_from_dataverse_exits_with_1()
    {
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.BadRequest, """{ "error": { "code": "0x80060888", "message": "Could not find a property named 'nme'." } }""");

        var result = await _dv.RunAsync("record", "query", "--table", "account", "--select", "nme", "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("dataverse", error.GetProperty("kind").GetString());
        Assert.Equal(400, error.GetProperty("status").GetInt32());
    }
}
