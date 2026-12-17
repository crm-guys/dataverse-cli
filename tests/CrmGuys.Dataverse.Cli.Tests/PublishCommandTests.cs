using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class PublishCommandTests : IDisposable
{
    private readonly DvHarness _dv = new();

    public PublishCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Publish_publishes_the_named_tables_and_web_resources_in_one_request()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page(Table("contact", custom: false)))
            .Respond(HttpStatusCode.OK, Page("""{ "webresourceid": "88888888-8888-8888-8888-888888888888", "name": "cts_/main.js" }"""))
            .Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("publish", "--table", "account", "--table", "contact", "--web-resource", "cts_/main.js", "--json")).Json();

        Assert.False(json.GetProperty("all").GetBoolean());
        Assert.Equal(["account", "contact"], json.GetProperty("tables").EnumerateArray().Select(t => t.GetString()));
        Assert.Empty(json.GetProperty("choices").EnumerateArray());
        Assert.Equal("cts_/main.js", Assert.Single(json.GetProperty("webResources").EnumerateArray()).GetString());
        var publish = _dv.Http.Requests[^1];
        Assert.EndsWith("/PublishXml", publish.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains(
            "<entity>account</entity><entity>contact</entity>",
            JsonDocument.Parse(publish.Body!).RootElement.GetProperty("ParameterXml").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_names_what_it_published()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.NoContent);

        var output = (await _dv.RunOkAsync("publish", "--table", "account")).Output;

        Assert.Equal("Published table 'account'.", output.Trim());
    }

    [Fact]
    public async Task Publish_all_publishes_everything()
    {
        _dv.Http.Respond(HttpStatusCode.OK, """{ "AsyncOperationId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa" }""")
            .Respond(HttpStatusCode.OK, """{ "statecode": 3, "statuscode": 30 }""");

        var result = await _dv.RunOkAsync("publish", "--all", "--json");

        var json = result.Json();
        Assert.True(json.GetProperty("all").GetBoolean());
        Assert.Equal("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", json.GetProperty("systemJobId").GetString());
        Assert.EndsWith("/PublishAllXmlAsync", _dv.Http.Requests[0].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("system job aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("--all", "--table", "account")]
    public async Task Publish_needs_either_names_or_all(params string[] options)
    {
        var result = await _dv.RunAsync(["publish", .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Publish_of_an_unknown_table_fails_without_publishing()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("publish", "--table", "cts_missing", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("dataverse", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Single(_dv.Http.Requests);
    }
}
