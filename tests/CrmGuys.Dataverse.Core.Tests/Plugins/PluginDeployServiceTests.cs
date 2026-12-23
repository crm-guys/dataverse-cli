using System.Net;
using System.Text;
using CrmGuys.Dataverse.Core.Plugins;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Plugins;

public sealed class PluginDeployServiceTests : IDisposable
{
    private const string Empty = """{ "value": [] }""";
    private const string MessageId = "33333333-3333-3333-3333-333333333333";
    private const string FilterId = "44444444-4444-4444-4444-444444444444";
    private const string AssemblyId = "55555555-5555-5555-5555-555555555555";
    private const string TypeId = "66666666-6666-6666-6666-666666666666";
    private const string StepId = "77777777-7777-7777-7777-777777777777";

    private readonly WebApiHarness _web = new();

    private static PluginAssembly Assembly { get; } = new(
        "Contoso.Plugins",
        "1.0.0.0",
        "neutral",
        "0123456789abcdef",
        new byte[] { 0xfb, 0xff },
        new HashSet<string> { "Contoso.P" },
        [
            new PluginType(
                "Contoso.P",
                [new PluginStep { TypeName = "Contoso.P", Message = "Update", Table = "account", Stage = 40, Name = "step" }],
                null),
        ]);

    public void Dispose() => _web.Dispose();

    [Fact]
    public async Task Deploys_a_new_assembly_in_one_change_set()
    {
        var service = Service(RespondNew().Respond(HttpStatusCode.OK));

        var result = await service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken);

        Assert.Equal([PluginPart.Assembly, PluginPart.Type, PluginPart.Step], result.Changes.Select(c => c.Kind));
        var batch = _web.Handler.Requests[^1];
        Assert.EndsWith("/$batch", batch.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.StartsWith("multipart/mixed; boundary=batch_", batch.Header("Content-Type"), StringComparison.Ordinal);
        Assert.Contains("POST https://contoso.crm4.dynamics.com/api/data/v9.2/pluginassemblies HTTP/1.1\r\nMSCRM.SolutionUniqueName: contoso_core\r\n", batch.Body!, StringComparison.Ordinal);
        Assert.Contains("\"content\":\"+/8=\"", batch.Body!, StringComparison.Ordinal);
        Assert.Contains($"/sdkmessagefilters({FilterId})", batch.Body!, StringComparison.Ordinal);
        Assert.Equal(3, batch.Body!.Split("Content-ID: ").Length - 1);
    }

    [Fact]
    public async Task Preview_writes_nothing()
    {
        var service = Service(RespondNew());

        var result = await service.PreviewAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Changes.Count);
        Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task A_failed_change_set_names_the_write_that_failed()
    {
        const string body = "--batchresponse_1\r\nContent-Type: application/http\r\nContent-ID: 3\r\n\r\nHTTP/1.1 400 Bad Request\r\n\r\n"
            + "{\"error\":{\"code\":\"0x80040216\",\"message\":\"Broken.\"}}\r\n--batchresponse_1--";
        var service = Service(RespondNew().Respond(HttpStatusCode.BadRequest, configure: r => r.Content = new StringContent(body, Encoding.UTF8)));

        var error = await Assert.ThrowsAsync<DataverseException>(
            () => service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken));

        Assert.Equal("Could not create step 'step': Broken.", error.Message);
        Assert.Equal("0x80040216", error.ErrorCode);
    }

    [Fact]
    public async Task A_lost_answer_counts_as_success_when_the_environment_shows_the_changes()
    {
        var handler = RespondNew().Fail(new HttpRequestException("connection reset"));
        RespondRegistered(handler);
        var service = Service(handler);
        var notices = new List<string>();
        service.Notice = notices.Add;

        var result = await service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Changes.Count);
        Assert.Contains("all changes were made", Assert.Single(notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_answer_is_an_error_when_the_changes_are_missing()
    {
        var service = Service(RespondNew(RespondNew(solution: true).Fail(new HttpRequestException("connection reset")), solution: false));

        var error = await Assert.ThrowsAsync<DataverseException>(
            () => service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken));

        Assert.Contains("--dry-run", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deployed_assembly_needs_no_write()
    {
        var handler = new FakeHttpHandler().Respond(HttpStatusCode.OK, SolutionPage);
        RespondRegistered(handler);
        var service = Service(handler);

        var result = await service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken);

        Assert.Empty(result.Changes);
        Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task A_table_without_the_message_is_an_input_error()
    {
        var service = Service(new FakeHttpHandler()
            .Respond(HttpStatusCode.OK, SolutionPage)
            .Respond(HttpStatusCode.OK, Empty)
            .Respond(HttpStatusCode.OK, Empty)
            .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "sdkmessageid": "{{MessageId}}", "name": "Update" }] }""")
            .Respond(HttpStatusCode.OK, Empty));

        var error = await Assert.ThrowsAsync<InputException>(
            () => service.DeployAsync(Assembly, "contoso_core", PluginDeployMode.Sync, TestContext.Current.CancellationToken));

        Assert.Contains("Table 'account'", error.Message, StringComparison.Ordinal);
    }

    private static string SolutionPage => $$"""
        { "value": [{ "solutionid": "{{SchemaFixtures.SolutionId}}", "uniquename": "contoso_core", "version": "1.0.0.0", "ismanaged": false,
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "customizationprefix": "cts" } }] }
        """;

    private static FakeHttpHandler RespondNew(FakeHttpHandler? handler = null, bool solution = true)
    {
        handler ??= new FakeHttpHandler();
        if (solution)
        {
            handler.Respond(HttpStatusCode.OK, SolutionPage);
        }

        return handler
            .Respond(HttpStatusCode.OK, Empty)
            .Respond(HttpStatusCode.OK, Empty)
            .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "sdkmessageid": "{{MessageId}}", "name": "Update" }] }""")
            .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "sdkmessagefilterid": "{{FilterId}}", "primaryobjecttypecode": "account" }] }""");
    }

    private static void RespondRegistered(FakeHttpHandler handler) => handler
        .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "pluginassemblyid": "{{AssemblyId}}", "name": "Contoso.Plugins", "version": "1.0.0.0", "ismanaged": false }] }""")
        .Respond(HttpStatusCode.OK, """{ "content": "+/8=" }""")
        .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "plugintypeid": "{{TypeId}}", "typename": "Contoso.P" }] }""")
        .Respond(HttpStatusCode.OK, $$"""
            { "value": [{ "sdkmessageprocessingstepid": "{{StepId}}", "name": "step", "stage": 40, "mode": 0, "rank": 1, "supporteddeployment": 0,
              "asyncautodelete": false, "statecode": 0, "ismanaged": false, "_plugintypeid_value": "{{TypeId}}",
              "sdkmessageid": { "name": "Update" }, "sdkmessagefilterid": { "primaryobjecttypecode": "account" },
              "sdkmessageprocessingstepid_sdkmessageprocessingstepimage": [] }] }
            """)
        .Respond(HttpStatusCode.OK, Empty)
        .Respond(HttpStatusCode.OK, $$"""{ "value": [{ "objectid": "{{AssemblyId}}" }, { "objectid": "{{StepId}}" }] }""");

    private PluginDeployService Service(FakeHttpHandler handler) => new(_web.CreateClient(handler: handler));
}
