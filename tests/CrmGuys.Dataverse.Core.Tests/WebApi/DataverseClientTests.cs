using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.WebApi;

public sealed class DataverseClientTests : IDisposable
{
    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Get_sends_a_token_for_the_environment_and_odata_headers()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "name": "x" }""");
        var client = _api.CreateClient();

        var result = await client.GetAsync<JsonElement>("solutions?$select=uniquename", Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal("x", result.GetProperty("name").GetString());
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://contoso.crm4.dynamics.com/api/data/v9.2/solutions?$select=uniquename", request.Uri.ToString());
        Assert.Equal("Bearer token-1", request.Header("Authorization"));
        Assert.Equal("application/json", request.Header("Accept"));
        Assert.Equal("4.0", request.Header("OData-Version"));
        Assert.Equal("4.0", request.Header("OData-MaxVersion"));
        Assert.Equal(["https://contoso.crm4.dynamics.com/.default"], _api.Credential.RequestedScopes);
    }

    [Theory]
    [InlineData("https://contoso.crm4.dynamics.com/api/data/v9.2/solutions")]
    [InlineData("/api/data/v9.2/solutions")]
    [InlineData("")]
    public async Task Paths_must_be_relative_to_the_web_api(string path)
    {
        var client = _api.CreateClient();

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAsync<JsonElement>(path, Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task GetCollection_follows_next_links()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, """{ "value": [1, 2], "@odata.nextLink": "https://contoso.crm4.dynamics.com/api/data/v9.2/solutions?$skiptoken=abc" }""")
            .Respond(HttpStatusCode.OK, """{ "value": [3] }""");
        var client = _api.CreateClient();

        var items = await client.GetCollectionAsync<int>("solutions", Ct);

        Assert.Equal([1, 2, 3], items);
        Assert.Equal("https://contoso.crm4.dynamics.com/api/data/v9.2/solutions?$skiptoken=abc", _api.Handler.Requests[1].Uri.ToString());
    }

    [Fact]
    public async Task GetCollection_refuses_a_next_link_to_another_host()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "value": [1], "@odata.nextLink": "https://elsewhere.example.com/api/data/v9.2/solutions" }""");
        var client = _api.CreateClient();

        await Assert.ThrowsAsync<DataverseException>(() => client.GetCollectionAsync<int>("solutions", Ct));
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task A_client_of_a_read_only_profile_reads_but_sends_no_change()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "name": "x" }""");
        var client = _api.CreateClient(readOnlyProfile: "prod");
        var values = new Dictionary<string, object?>();
        Func<Task>[] changes =
        [
            () => client.CreateAsync<JsonElement>("publishers", values, Ct),
            () => client.CreateForIdAsync("accounts", values, null, longRunning: false, Ct),
            () => client.UpdateAsync("accounts(1)", values, Ct),
            () => client.ReplaceAsync("EntityDefinitions(1)", values, null, longRunning: true, Ct),
            () => client.DeleteAsync("accounts(1)", longRunning: false, Ct),
            () => client.InvokeAsync("PublishXml", values, longRunning: true, Ct),
            () => client.InvokeAsync<JsonElement>("AddSolutionComponent", values, longRunning: false, Ct),
            () => client.ExecuteChangeSetAsync([new(HttpMethod.Post, "accounts", values, "create an account")], Ct),
        ];

        await client.GetAsync<JsonElement>("solutions", Ct);
        foreach (var change in changes)
        {
            var ex = await Assert.ThrowsAsync<ReadOnlyProfileException>(change);
            Assert.Equal("prod", ex.ProfileName);
            Assert.Equal(WebApiHarness.Contoso, ex.Environment);
        }

        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Create_posts_json_and_asks_for_the_created_record()
    {
        _api.Handler.Respond(HttpStatusCode.Created, """{ "id": 7 }""");
        var client = _api.CreateClient();

        var created = await client.CreateAsync<JsonElement>("publishers?$select=id", new Dictionary<string, object?> { ["uniquename"] = "contoso" }, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal(7, created.GetProperty("id").GetInt32());
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("""{"uniquename":"contoso"}""", request.Body);
        Assert.Equal("return=representation", request.Header("Prefer"));
        Assert.StartsWith("application/json", request.Header("Content-Type"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_patches_only_an_existing_record()
    {
        _api.Handler.Respond(HttpStatusCode.NoContent);
        var client = _api.CreateClient();

        await client.UpdateAsync("solutions(00000000-0000-0000-0000-000000000001)", new Dictionary<string, object?> { ["version"] = "1.0.0.1" }, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("*", request.Header("If-Match"));
        Assert.Equal("""{"version":"1.0.0.1"}""", request.Body);
    }

    [Fact]
    public async Task An_error_answer_carries_status_code_and_message()
    {
        _api.Handler.Respond(HttpStatusCode.BadRequest, """{ "error": { "code": "0x80040217", "message": "The record does not exist." } }""");
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => client.GetAsync<JsonElement>("solutions(1)", Ct));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("0x80040217", ex.ErrorCode);
        Assert.Equal("The record does not exist.", ex.Message);
    }

    [Fact]
    public async Task An_error_answer_without_dataverse_error_json_reports_the_status()
    {
        _api.Handler.Respond(HttpStatusCode.Forbidden, configure: r => r.Content = new StringContent("<html>denied</html>"));
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => client.GetAsync<JsonElement>("solutions", Ct));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Null(ex.ErrorCode);
        Assert.Equal("HTTP 403 Forbidden: <html>denied</html>", ex.Message);
    }

    [Fact]
    public async Task A_credential_failure_propagates_without_a_request()
    {
        _api.Credential.Failure = new InvalidOperationException("sign-in cancelled");
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync<JsonElement>("solutions", Ct));

        Assert.Equal("sign-in cancelled", ex.Message);
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Unexpected_json_is_a_dataverse_exception()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "value": "not a list" }""");
        var client = _api.CreateClient();

        await Assert.ThrowsAsync<DataverseException>(() => client.GetCollectionAsync<int>("solutions", Ct));
    }

    [Fact]
    public async Task GetCollection_sends_extra_headers_and_stops_after_max_items()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, """{ "value": [1, 2], "@odata.nextLink": "https://contoso.crm4.dynamics.com/api/data/v9.2/accounts?$skiptoken=abc" }""")
            .Respond(HttpStatusCode.OK, """{ "value": [3, 4], "@odata.nextLink": "https://contoso.crm4.dynamics.com/api/data/v9.2/accounts?$skiptoken=def" }""");
        var client = _api.CreateClient();

        var items = await client.GetCollectionAsync<int>("accounts", new Dictionary<string, string> { ["Prefer"] = "odata.maxpagesize=2" }, 3, Ct);

        Assert.Equal([1, 2, 3], items);
        Assert.Equal(2, _api.Handler.Requests.Count);
        Assert.All(_api.Handler.Requests, r => Assert.Equal("odata.maxpagesize=2", r.Header("Prefer")));
    }

    [Fact]
    public async Task CreateForId_returns_the_id_of_the_entity_id_header_and_sends_extra_headers()
    {
        var id = Guid.NewGuid();
        _api.Handler.Respond(
            HttpStatusCode.NoContent,
            configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/EntityDefinitions({id})"));
        var client = _api.CreateClient();

        var created = await client.CreateForIdAsync(
            "EntityDefinitions", new { SchemaName = "cts_project" }, new Dictionary<string, string> { ["MSCRM.SolutionUniqueName"] = "contoso_core" }, longRunning: true, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal(id, created);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("contoso_core", request.Header("MSCRM.SolutionUniqueName"));
        Assert.Null(request.Header("Prefer"));
        Assert.Equal("cts_project", JsonDocument.Parse(request.Body!).RootElement.GetProperty("schemaName").GetString());
    }

    [Fact]
    public async Task CreateForId_fails_when_dataverse_reports_no_id()
    {
        _api.Handler.Respond(HttpStatusCode.NoContent);
        var client = _api.CreateClient();

        await Assert.ThrowsAsync<DataverseException>(() => client.CreateForIdAsync("accounts", new { name = "x" }, null, longRunning: false, Ct));
    }

    [Fact]
    public async Task Invoke_posts_the_parameters_to_the_action_and_reads_the_answer()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "id": "x" }""");
        var client = _api.CreateClient();

        var result = await client.InvokeAsync<JsonElement>("AddSolutionComponent", new Dictionary<string, object?> { ["ComponentType"] = 1 }, longRunning: false, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal("x", result.GetProperty("id").GetString());
        Assert.Equal("https://contoso.crm4.dynamics.com/api/data/v9.2/AddSolutionComponent", request.Uri.ToString());
        Assert.Equal(1, JsonDocument.Parse(request.Body!).RootElement.GetProperty("ComponentType").GetInt32());
    }

    [Fact]
    public async Task Invoke_without_a_result_accepts_an_answer_without_a_body()
    {
        _api.Handler.Respond(HttpStatusCode.NoContent);
        var client = _api.CreateClient();

        await client.InvokeAsync("PublishXml", new Dictionary<string, object?> { ["ParameterXml"] = "<importexportxml />" }, longRunning: true, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal("https://contoso.crm4.dynamics.com/api/data/v9.2/PublishXml", request.Uri.ToString());
    }

    [Fact]
    public async Task Delete_sends_a_delete_request()
    {
        _api.Handler.Respond(HttpStatusCode.NoContent);
        var client = _api.CreateClient();

        await client.DeleteAsync("EntityDefinitions(11111111-1111-1111-1111-111111111111)", longRunning: true, Ct);

        var request = Assert.Single(_api.Handler.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.EndsWith("EntityDefinitions(11111111-1111-1111-1111-111111111111)", request.Uri.ToString(), StringComparison.Ordinal);
    }
}
