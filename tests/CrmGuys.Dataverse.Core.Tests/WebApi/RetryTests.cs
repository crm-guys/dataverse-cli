using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.WebApi;

public sealed class RetryTests : IDisposable
{
    private static readonly Dictionary<string, object?> Body = new() { ["name"] = "x" };

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllMethods => ["GET", "POST", "PATCH"];

    public static TheoryData<string> UnsafeMethods => ["POST", "PATCH"];

    [Theory]
    [MemberData(nameof(AllMethods))]
    public async Task Throttling_is_retried_for_every_method_after_Retry_After(string method)
    {
        _api.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)))
            .Respond(Success(method), "{}");
        var client = _api.CreateClient();

        await _api.RunAsync(() => Send(client, method));

        var requests = _api.Handler.Requests;
        Assert.Equal(2, requests.Count);
        Assert.InRange(requests[1].At - requests[0].At, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(40));
        Assert.Equal(requests[0].Body, requests[1].Body);
    }

    [Fact]
    public async Task Retry_After_as_a_date_is_honoured()
    {
        _api.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => r.Headers.RetryAfter = new RetryConditionHeaderValue(_api.Time.GetUtcNow().AddSeconds(20)))
            .Respond(HttpStatusCode.OK, "{}");
        var client = _api.CreateClient();

        await _api.RunAsync(() => Send(client, "GET"));

        var requests = _api.Handler.Requests;
        Assert.InRange(requests[1].At - requests[0].At, TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(30));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task Server_errors_are_retried_for_GET(HttpStatusCode status)
    {
        _api.Handler.Respond(status).Respond(HttpStatusCode.OK, "{}");
        var client = _api.CreateClient();

        await _api.RunAsync(() => Send(client, "GET"));

        Assert.Equal(2, _api.Handler.Requests.Count);
    }

    [Theory]
    [MemberData(nameof(UnsafeMethods))]
    public async Task Server_errors_are_not_retried_for_methods_that_may_have_taken_effect(string method)
    {
        _api.Handler.Respond(HttpStatusCode.ServiceUnavailable, """{ "error": { "code": "0x1", "message": "busy" } }""");
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => _api.RunAsync(() => Send(client, method)));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Network_failures_are_retried_for_GET()
    {
        _api.Handler.Fail(new HttpRequestException("connection reset")).Respond(HttpStatusCode.OK, "{}");
        var client = _api.CreateClient();

        await _api.RunAsync(() => Send(client, "GET"));

        Assert.Equal(2, _api.Handler.Requests.Count);
    }

    [Theory]
    [MemberData(nameof(UnsafeMethods))]
    public async Task Network_failures_are_not_retried_for_methods_that_may_have_taken_effect(string method)
    {
        _api.Handler.Fail(new HttpRequestException("connection reset"));
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => _api.RunAsync(() => Send(client, method)));

        Assert.Null(ex.StatusCode);
        Assert.IsType<HttpRequestException>(ex.InnerException);
        Assert.Contains("connection reset", ex.Message, StringComparison.Ordinal);
        Assert.Single(_api.Handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Client_errors_are_not_retried(HttpStatusCode status)
    {
        _api.Handler.Respond(status);
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => _api.RunAsync(() => Send(client, "GET")));

        Assert.Equal(status, ex.StatusCode);
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Retries_stop_after_the_limit_and_report_the_last_answer()
    {
        for (var i = 0; i < 6; i++)
        {
            _api.Handler.Respond(HttpStatusCode.TooManyRequests, """{ "error": { "code": "0x80072322", "message": "Number of requests exceeded the limit." } }""");
        }

        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() => _api.RunAsync(() => Send(client, "GET"), TimeSpan.FromMinutes(1)));

        Assert.Equal(HttpStatusCode.TooManyRequests, ex.StatusCode);
        Assert.Equal("0x80072322", ex.ErrorCode);
        Assert.Equal(6, _api.Handler.Requests.Count);
    }

    [Fact]
    public async Task Every_attempt_gets_a_token_from_the_credential()
    {
        _api.Handler.Respond(HttpStatusCode.TooManyRequests).Respond(HttpStatusCode.OK, "{}");
        var client = _api.CreateClient();

        await _api.RunAsync(() => Send(client, "GET"));

        Assert.Equal(["Bearer token-1", "Bearer token-2"], _api.Handler.Requests.Select(r => r.Header("Authorization")));
    }

    private static HttpStatusCode Success(string method) => method == "PATCH" ? HttpStatusCode.NoContent : HttpStatusCode.OK;

    private static async Task<bool> Send(DataverseClient client, string method)
    {
        switch (method)
        {
            case "GET":
                await client.GetAsync<JsonElement>("solutions", Ct);
                break;
            case "POST":
                await client.CreateAsync<JsonElement>("solutions", Body, Ct);
                break;
            default:
                await client.UpdateAsync("solutions(1)", Body, Ct);
                break;
        }

        return true;
    }
}
