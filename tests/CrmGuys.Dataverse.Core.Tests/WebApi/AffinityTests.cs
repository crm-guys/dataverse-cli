using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.WebApi;

public sealed class AffinityTests : IDisposable
{
    private const string Host = "contoso.crm4.dynamics.com";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Affinity_cookies_set_by_one_run_are_sent_by_the_next()
    {
        var firstRun = _api.Handler.Respond(HttpStatusCode.OK, "{}", r => SetCookies(r,
            "ARRAffinity=abc; path=/; HttpOnly; Domain=contoso.crm4.dynamics.com",
            "ARRAffinitySameSite=abc; path=/; HttpOnly; SameSite=None; Secure",
            "ReqClientId=123; expires=Fri, 01-Jan-2100 00:00:00 GMT; path=/"));
        await _api.CreateClient().GetAsync<JsonElement>("WhoAmI", Ct);

        var nextRun = new FakeHttpHandler().Respond(HttpStatusCode.OK, "{}");
        await _api.CreateClient(handler: nextRun).GetAsync<JsonElement>("WhoAmI", Ct);

        Assert.Null(firstRun.Header(0, "Cookie"));
        Assert.Equal("ARRAffinity=abc; ARRAffinitySameSite=abc", nextRun.Header(0, "Cookie"));
    }

    [Fact]
    public async Task A_new_affinity_cookie_replaces_the_stored_one_within_the_run()
    {
        new AffinityStore(_api.Home).Set("dev", Host, "ARRAffinity=old; ARRAffinitySameSite=old");
        _api.Handler
            .Respond(HttpStatusCode.TooManyRequests, configure: r => SetCookies(r, "ARRAffinity=new; path=/"))
            .Respond(HttpStatusCode.OK, "{}");

        await _api.RunAsync(() => _api.CreateClient().GetAsync<JsonElement>("WhoAmI", Ct));

        Assert.Equal("ARRAffinity=old; ARRAffinitySameSite=old", _api.Handler.Header(0, "Cookie"));
        Assert.Equal("ARRAffinity=new; ARRAffinitySameSite=old", _api.Handler.Header(1, "Cookie"));
        Assert.Equal("ARRAffinity=new; ARRAffinitySameSite=old", new AffinityStore(_api.Home).Get("dev", Host));
    }

    [Fact]
    public async Task Affinity_is_kept_per_scope_and_scopes_ignore_case()
    {
        new AffinityStore(_api.Home).Set("dev", Host, "ARRAffinity=dev");
        _api.Handler.Respond(HttpStatusCode.OK, "{}").Respond(HttpStatusCode.OK, "{}");

        await _api.CreateClient("DEV").GetAsync<JsonElement>("WhoAmI", Ct);
        await _api.CreateClient("test").GetAsync<JsonElement>("WhoAmI", Ct);

        Assert.Equal("ARRAffinity=dev", _api.Handler.Header(0, "Cookie"));
        Assert.Null(_api.Handler.Header(1, "Cookie"));
    }

    [Fact]
    public async Task Runs_without_a_profile_keep_affinity_apart_from_every_profile()
    {
        _api.Handler.Respond(HttpStatusCode.OK, "{}", r => SetCookies(r, "ARRAffinity=env"));
        await _api.CreateClient(AffinityStore.EnvironmentScope).GetAsync<JsonElement>("WhoAmI", Ct);

        var nextRun = new FakeHttpHandler().Respond(HttpStatusCode.OK, "{}");
        await _api.CreateClient(AffinityStore.EnvironmentScope, nextRun).GetAsync<JsonElement>("WhoAmI", Ct);

        Assert.Equal("ARRAffinity=env", nextRun.Header(0, "Cookie"));
        Assert.Null(new AffinityStore(_api.Home).Get("environment", Host));
        Assert.True(File.Exists(Path.Combine(_api.Home.Path, "affinity", "_environment", Host)));
    }

    [Fact]
    public async Task Without_a_scope_no_affinity_is_sent_or_kept()
    {
        var firstRun = _api.Handler.Respond(HttpStatusCode.OK, "{}", r => SetCookies(r, "ARRAffinity=abc"));

        await _api.CreateClient(affinityScope: null).GetAsync<JsonElement>("WhoAmI", Ct);

        Assert.Null(_api.Handler.Header(0, "Cookie"));
        Assert.False(Directory.Exists(Path.Combine(_api.Home.Path, "affinity")));
    }

    [Fact]
    public void Remove_forgets_every_host_of_a_scope()
    {
        var store = new AffinityStore(_api.Home);
        store.Set("dev", Host, "ARRAffinity=a");
        store.Set("dev", "fabrikam.crm.dynamics.com", "ARRAffinity=b");
        store.Set("test", Host, "ARRAffinity=c");

        store.Remove("Dev");

        var fresh = new AffinityStore(_api.Home);
        Assert.Null(store.Get("dev", Host));
        Assert.Null(fresh.Get("dev", "fabrikam.crm.dynamics.com"));
        Assert.Equal("ARRAffinity=c", fresh.Get("test", Host));
    }

    [Theory]
    [InlineData("../escape", Host)]
    [InlineData("dev", "bad/host")]
    public void Scopes_and_hosts_cannot_leave_the_affinity_directory(string scope, string host)
    {
        Assert.Throws<ArgumentException>(() => new AffinityStore(_api.Home).Get(scope, host));
    }

    [Theory]
    [InlineData(null, new[] { "ARRAffinity=a; path=/" }, "ARRAffinity=a")]
    [InlineData("ARRAffinity=a; ARRAffinitySameSite=a", new[] { "ARRAffinitySameSite=b; Secure" }, "ARRAffinity=a; ARRAffinitySameSite=b")]
    [InlineData("ARRAffinity=a", new[] { "other=x", "ARRAffinityX" }, "ARRAffinity=a")]
    [InlineData(null, new[] { "other=x" }, null)]
    public void Merge_replaces_affinity_cookies_by_name_and_ignores_others(string? stored, string[] setCookies, string? expected)
    {
        Assert.Equal(expected, AffinityCookieHandler.Merge(stored, setCookies));
    }

    private static void SetCookies(HttpResponseMessage response, params string[] cookies)
    {
        foreach (var cookie in cookies)
        {
            response.Headers.TryAddWithoutValidation("Set-Cookie", cookie);
        }
    }
}

internal static class FakeHttpHandlerExtensions
{
    public static string? Header(this FakeHttpHandler handler, int request, string name) => handler.Requests[request].Header(name);
}
