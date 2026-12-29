using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Choices;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Customizations;

public sealed class PublishServiceTests : IDisposable
{
    private const string WebResourceId = "88888888-8888-8888-8888-888888888888";
    private const string Locked =
        """{ "error": { "code": "0x8004F063", "message": "Cannot start another [Publish] because there is a previous [PublishAll] running at this moment. Use Solution History for more details." } }""";

    private readonly WebApiHarness _api = new();
    private const string JobId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";

    private readonly List<string> _notices = [];

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(params string[] items) => TableServiceTests.Page(items);

    private static string ParameterXml(RecordedRequest request) =>
        JsonDocument.Parse(request.Body!).RootElement.GetProperty("ParameterXml").GetString()!;

    private PublishService Service() => new(_api.CreateClient(), _api.Time) { Notice = _notices.Add };

    [Fact]
    public async Task Publish_checks_every_name_then_publishes_them_in_one_request()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("contact", custom: false)))
            .Respond(HttpStatusCode.OK, ChoiceServiceTests.ChoiceJson())
            .Respond(HttpStatusCode.OK, Page($$"""{ "webresourceid": "{{WebResourceId}}", "name": "cts_/scripts/main.js" }"""))
            .RespondNoTableDrafts(tables: 2)
            .RespondNoWebResourceDraft(WebResourceId, "cts_/scripts/main.js")
            .Respond(HttpStatusCode.NoContent);

        var result = await Service().PublishAsync(
            new PublishRequest { Tables = ["Account", "account", "contact"], Choices = ["cts_priority"], WebResources = ["cts_/scripts/main.js"] },
            Ct);

        Assert.Equal(["account", "contact"], result.Tables);
        Assert.Equal(["cts_priority"], result.Choices);
        Assert.Equal(["cts_/scripts/main.js"], result.WebResources);
        Assert.Empty(result.Drafts);
        var publish = _api.Handler.Requests[^1];
        Assert.Equal(19, _api.Handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, publish.Method);
        Assert.EndsWith("/PublishXml", publish.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(
            "<importexportxml><entities><entity>account</entity><entity>contact</entity></entities>"
                + "<optionsets><optionset>cts_priority</optionset></optionsets>"
                + $"<webresources><webresource>{{{WebResourceId}}}</webresource></webresources></importexportxml>",
            ParameterXml(publish));
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Publish_returns_the_drafts_that_went_live()
    {
        const string ViewId = "20000000-0000-0000-0000-000000000001";
        string View(string fetchXml) => DraftResponses.Record(
            ("savedqueryid", ViewId), ("name", "Active Accounts"), ("returnedtypecode", "account"), ("fetchxml", fetchXml), ("layoutxml", "<grid />"));
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(View("<fetch />")))
            .Respond(HttpStatusCode.OK, Page(View("<fetch top=\"5\" />")))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.NoContent);

        var result = await Service().PublishAsync(new PublishRequest { Tables = ["account"] }, Ct);

        var draft = Assert.Single(result.Drafts);
        Assert.Equal((DraftKind.View, Guid.Parse(ViewId), "account"), (draft.Kind, draft.Id, draft.Table));
        Assert.Equal(["fetchxml"], draft.Changed);
        Assert.EndsWith("/PublishXml", _api.Handler.Requests[^1].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_lists_the_drafts_and_publishes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page($$"""{ "webresourceid": "{{WebResourceId}}", "name": "cts_/main.js" }"""))
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("webresourceid", WebResourceId), ("name", "cts_/main.js"), ("content", "YQ==")))
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("webresourceid", WebResourceId), ("name", "cts_/main.js"), ("content", "Yg==")));

        var result = await Service().PreviewAsync(new PublishRequest { WebResources = ["cts_/main.js"] }, Ct);

        Assert.Equal(["cts_/main.js"], result.WebResources);
        var draft = Assert.Single(result.Drafts);
        Assert.Equal(DraftKind.WebResource, draft.Kind);
        Assert.Equal(["content"], draft.Changed);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Preview_without_names_is_an_input_error()
    {
        await Assert.ThrowsAsync<InputException>(() => Service().PreviewAsync(new PublishRequest(), Ct));

        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Publish_of_an_unknown_table_publishes_nothing()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().PublishAsync(new PublishRequest { Tables = ["cts_missing"] }, Ct));

        Assert.Contains("Table 'cts_missing' does not exist", error.Message, StringComparison.Ordinal);
        Assert.Single(_api.Handler.Requests);
    }

    [Fact]
    public async Task Publish_without_names_is_an_input_error()
    {
        await Assert.ThrowsAsync<InputException>(() => Service().PublishAsync(new PublishRequest(), Ct));

        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Publish_waits_while_another_customization_runs()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false)))
            .RespondNoTableDrafts()
            .Respond(HttpStatusCode.BadRequest, Locked)
            .Respond(HttpStatusCode.NoContent);
        var service = Service();

        await _api.RunAsync(() => service.PublishAsync(new PublishRequest { Tables = ["account"] }, Ct));

        var posts = _api.Handler.Requests.Where(r => r.Method == HttpMethod.Post).ToList();
        Assert.Equal(2, posts.Count);
        Assert.InRange(posts[1].At - posts[0].At, PublishService.LockRetryDelay, PublishService.LockRetryDelay + TimeSpan.FromSeconds(2));
        var notice = Assert.Single(_notices);
        Assert.StartsWith("Cannot start another [Publish]", notice, StringComparison.Ordinal);
        Assert.EndsWith("Trying again in 10 seconds.", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lock_sent_as_throttling_is_waited_out_too()
    {
        // Dataverse answers a publish during another publish with 429 and SolutionConcurrencyFailure
        const string Concurrency =
            """{ "error": { "code": "0x80071151", "message": "Cannot start the requested operation [Publish] because there is another [PublishAll] running at this moment." } }""";
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false))).RespondNoTableDrafts();
        for (var i = 0; i < 6; i++)
        {
            _api.Handler.Respond(HttpStatusCode.TooManyRequests, Concurrency);
        }

        _api.Handler.Respond(HttpStatusCode.NoContent);
        var service = Service();

        await _api.RunAsync(() => service.PublishAsync(new PublishRequest { Tables = ["account"] }, Ct));

        Assert.Equal(7, _api.Handler.Requests.Count(r => r.Method == HttpMethod.Post));
        Assert.Single(_notices);
    }

    [Fact]
    public async Task Publish_gives_up_when_other_customizations_keep_running()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false))).RespondNoTableDrafts();
        for (var i = 0; i < 80; i++)
        {
            _api.Handler.Respond(HttpStatusCode.BadRequest, Locked);
        }

        var service = Service();

        var error = await Assert.ThrowsAsync<DataverseException>(() =>
            _api.RunAsync(() => service.PublishAsync(new PublishRequest { Tables = ["account"] }, Ct)));

        Assert.Equal("0x8004F063", error.ErrorCode);
        var posts = _api.Handler.Requests.Where(r => r.Method == HttpMethod.Post).ToList();
        Assert.InRange(posts[^1].At - posts[0].At, PublishService.LockWaitLimit - (2 * PublishService.LockRetryDelay), PublishService.LockWaitLimit);
    }

    [Fact]
    public async Task Other_errors_are_not_retried()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false)))
            .RespondNoTableDrafts()
            .Respond(HttpStatusCode.Forbidden, """{ "error": { "code": "0x80040220", "message": "Principal user is missing prvPublishCustomization privilege." } }""");

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().PublishAsync(new PublishRequest { Tables = ["account"] }, Ct));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Single(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Publish_all_starts_a_system_job_and_waits_for_it()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, $$"""{ "AsyncOperationId": "{{JobId}}" }""")
            .Respond(HttpStatusCode.OK, """{ "statecode": 2, "statuscode": 20 }""")
            .Respond(HttpStatusCode.OK, """{ "statecode": 3, "statuscode": 30 }""");
        var service = Service();

        var job = await _api.RunAsync(() => service.PublishAllAsync(Ct));

        Assert.Equal(Guid.Parse(JobId), job);
        var requests = _api.Handler.Requests;
        Assert.EndsWith("/PublishAllXmlAsync", requests[0].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("{}", requests[0].Body);
        Assert.Contains($"asyncoperations({JobId})", requests[1].Uri.ToString(), StringComparison.Ordinal);
        Assert.InRange(requests[2].At - requests[1].At, PublishService.JobPollInterval, PublishService.JobPollInterval + TimeSpan.FromSeconds(2));
        Assert.Contains(JobId, Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_all_reports_a_failed_system_job()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, $$"""{ "AsyncOperationId": "{{JobId}}" }""")
            .Respond(HttpStatusCode.OK, """{ "statecode": 3, "statuscode": 31, "message": "details", "friendlymessage": "Publishing failed." }""");

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().PublishAllAsync(Ct));

        Assert.Contains(JobId, error.Message, StringComparison.Ordinal);
        Assert.EndsWith("Publishing failed.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParameterXml_leaves_out_empty_lists_and_escapes_names()
    {
        var xml = PublishService.ParameterXml([], ["a<b"], [], []);

        Assert.Equal("<importexportxml><optionsets><optionset>a&lt;b</optionset></optionsets></importexportxml>", xml);
    }

    [Fact]
    public async Task Choice_that_is_not_a_choice_is_a_conflict()
    {
        _api.Handler.Respond(HttpStatusCode.OK, ChoiceServiceTests.ChoiceJson("Boolean"));

        await Assert.ThrowsAsync<SchemaConflictException>(() => Service().PublishAsync(new PublishRequest { Choices = ["cts_priority"] }, Ct));

        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
    }
}
