using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.WebApi;

public sealed class TimeoutTests : IDisposable
{
    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void RespondCreatedAfter(TimeSpan delay) =>
        _api.Handler.RespondAfter(
            delay,
            HttpStatusCode.NoContent,
            configure: r => r.Headers.Add("OData-EntityId", "https://contoso.crm4.dynamics.com/api/data/v9.2/EntityDefinitions(11111111-1111-1111-1111-111111111111)"));

    [Fact]
    public async Task An_attempt_is_abandoned_after_the_attempt_timeout()
    {
        RespondCreatedAfter(TimeSpan.FromMinutes(3));
        var client = _api.CreateClient();

        var ex = await Assert.ThrowsAsync<DataverseException>(() =>
            _api.RunAsync(() => client.CreateForIdAsync("accounts", new { name = "x" }, null, longRunning: false, Ct)));

        Assert.Contains("did not answer in time", ex.Message, StringComparison.Ordinal);
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task A_long_running_request_may_take_longer()
    {
        RespondCreatedAfter(TimeSpan.FromMinutes(3));
        var client = _api.CreateClient();

        var id = await _api.RunAsync(() => client.CreateForIdAsync("EntityDefinitions", new { SchemaName = "cts_project" }, null, longRunning: true, Ct));

        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), id);
    }

    [Fact]
    public async Task A_long_running_request_is_abandoned_after_its_own_timeout()
    {
        RespondCreatedAfter(TimeSpan.FromMinutes(11));
        var client = _api.CreateClient();

        await Assert.ThrowsAsync<DataverseException>(() =>
            _api.RunAsync(() => client.CreateForIdAsync("EntityDefinitions", new { SchemaName = "cts_project" }, null, longRunning: true, Ct)));
    }
}
