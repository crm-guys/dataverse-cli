using System.Net;
using System.Text;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Tests.WebResources;

public sealed class WebResourceDeployServiceTests : IDisposable
{
    private const string ScriptId = "33333333-3333-3333-3333-333333333333";
    private const string ResxId = "44444444-4444-4444-4444-444444444444";
    private const string OtherId = "55555555-5555-5555-5555-555555555555";
    private const string Script = "cts_/account.js";
    private const string Resx = "cts_/account.1031.resx";
    private const string Linked =
        """<Dependencies><Dependency componentType="WebResource"><Library name="CTS_/account.1031.resx" libraryUniqueId="{99999999-9999-9999-9999-999999999999}" /></Dependency></Dependencies>""";

    private readonly WebApiHarness _web = new();
    private readonly TempDirectory _temp = new();
    private readonly List<string> _notices = [];

    public void Dispose()
    {
        _web.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creates_language_files_before_the_script_that_links_them_then_publishes()
    {
        Respond(published: [], drafts: [], members: []).Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        var result = await Service().DeployAsync(ScriptWithResx(), "contoso_core", default, Ct);

        Assert.Equal([(WebResourceAction.Create, Resx), (WebResourceAction.Create, Script)], result.Changes.Select(c => (c.Action, c.Name)));
        var writes = Writes(_web.Handler.Requests[^2]);
        Assert.Equal(["POST webresourceset", "POST webresourceset"], writes.Select(w => w.Request));
        Assert.Equal(2, _web.Handler.Requests[^2].Body!.Split("MSCRM.SolutionUniqueName: contoso_core\r\n").Length - 1);
        var resx = writes[0].Body;
        Assert.Equal(1031, resx.GetProperty("languagecode").GetInt32());
        Assert.Equal(12, resx.GetProperty("webresourcetype").GetInt32());
        Assert.Equal(Resx, resx.GetProperty("displayname").GetString());
        var script = writes[1].Body;
        Assert.Equal("Account form", script.GetProperty("displayname").GetString());
        Assert.Equal(Base64("var a;"), script.GetProperty("content").GetString());
        Assert.Equal(
            $$"""<Dependencies><Dependency componentType="WebResource"><Library name="{{Resx}}" displayName="{{Resx}}" libraryUniqueId="{{{resx.GetProperty("webresourceid").GetGuid()}}}" /></Dependency></Dependencies>""",
            script.GetProperty("dependencyxml").GetString());
        var publish = _web.Handler.Requests[^1];
        Assert.EndsWith("/PublishXml", publish.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.All(result.Changes, c => Assert.Contains(c.Id.ToString("B"), publish.Body!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Matching_web_resources_need_no_write_and_no_publish()
    {
        string[] records = [Record(ScriptId, Script, "var a;", dependencies: Linked, displayName: "Account form"), Record(ResxId, Resx, "<root />", language: 1031, displayName: "Kept")];
        Respond(records, records, [ScriptId, ResxId]);

        var result = await Service().DeployAsync(ScriptWithResx(), "contoso_core", default, Ct);

        Assert.Empty(result.Changes);
        Assert.Equal(2, result.Unchanged);
        Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Updates_only_what_differs_and_keeps_existing_dependencies()
    {
        const string other = """<Dependencies><Dependency componentType="WebResource"><Library name="cts_/lib.js" /></Dependency><Dependency componentType="Attribute"><Attribute attributeId="1" /></Dependency></Dependencies>""";
        string[] records = [Record(ScriptId, Script, "var old;", dependencies: other, displayName: "Account form"), Record(ResxId, Resx, "<root />")];
        Respond(records, records, [ScriptId]).Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        var result = await Service().DeployAsync(ScriptWithResx(), "contoso_core", default, Ct);

        Assert.Equal(
            [
                (WebResourceAction.Update, Resx, "languagecode"),
                (WebResourceAction.AddToSolution, Resx, string.Empty),
                (WebResourceAction.Update, Script, "content,dependencyxml"),
            ],
            result.Changes.Select(c => (c.Action, c.Name, string.Join(",", c.Changed))));
        var writes = Writes(_web.Handler.Requests[^2]);
        Assert.Equal("POST AddSolutionComponent", writes[1].Request);
        Assert.Equal((Guid.Parse(ResxId), "contoso_core"), (writes[1].Body.GetProperty("ComponentId").GetGuid(), writes[1].Body.GetProperty("SolutionUniqueName").GetString()));
        var update = writes[2];
        Assert.Equal($"PATCH webresourceset({ScriptId})", update.Request);
        Assert.Equal(
            $$"""<Dependencies><Dependency componentType="WebResource"><Library name="cts_/lib.js" /><Library name="{{Resx}}" displayName="{{Resx}}" libraryUniqueId="{{{ResxId}}}" /></Dependency><Dependency componentType="Attribute"><Attribute attributeId="1" /></Dependency></Dependencies>""",
            update.Body.GetProperty("dependencyxml").GetString());
    }

    [Fact]
    public async Task A_draft_that_differs_from_the_file_is_not_replaced()
    {
        Respond([Record(ScriptId, Script, "var published;")], [Record(ScriptId, Script, "var draft;")], [ScriptId]);

        var error = await Assert.ThrowsAsync<UnpublishedChangesException>(() => Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct));

        Assert.Equal(("webresource", Script), (error.Table, error.Draft?.Name));
        Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Overwrite_draft_replaces_the_draft()
    {
        Respond([Record(ScriptId, Script, "var published;")], [Record(ScriptId, Script, "var draft;")], [ScriptId]).Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        var result = await Service().DeployAsync(OnlyScript(), "contoso_core", new WebResourceDeployOptions(Prune: false, OverwriteDraft: true), Ct);

        Assert.Equal(WebResourceAction.Update, Assert.Single(result.Changes).Action);
    }

    [Fact]
    public async Task A_draft_that_equals_the_file_is_only_published()
    {
        Respond([Record(ScriptId, Script, "var old;")], [Record(ScriptId, Script, "var a;")], [ScriptId]).Respond(HttpStatusCode.NoContent);

        var result = await Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct);

        Assert.Equal(WebResourceAction.Publish, Assert.Single(result.Changes).Action);
        Assert.EndsWith("/PublishXml", _web.Handler.Requests[^1].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Single(_web.Handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_prune_deletes_unmanaged_web_resources_of_the_solution(bool prune)
    {
        var record = Record(ScriptId, Script, "var a;");
        Respond(
                [record],
                [record],
                [ScriptId, OtherId, ResxId],
                others: [Record(OtherId, "cts_/old.js", string.Empty), Record(ResxId, "cts_/managed.js", string.Empty, managed: true)])
            .Respond(HttpStatusCode.OK);

        var result = await Service().DeployAsync(OnlyScript(), "contoso_core", new WebResourceDeployOptions(prune, OverwriteDraft: false), Ct);

        Assert.Contains(new KeptWebResource("cts_/managed.js", Guid.Parse(ResxId), KeptWebResourceReason.Managed), result.Kept);
        if (prune)
        {
            Assert.Equal((WebResourceAction.Delete, "cts_/old.js"), (Assert.Single(result.Changes).Action, result.Changes[0].Name));
            Assert.Equal([$"DELETE webresourceset({OtherId})"], Writes(_web.Handler.Requests[^1]).Select(w => w.Request));
        }
        else
        {
            Assert.Empty(result.Changes);
            Assert.Contains(new KeptWebResource("cts_/old.js", Guid.Parse(OtherId), KeptWebResourceReason.NotPruned), result.Kept);
            Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        }
    }

    [Theory]
    [InlineData("cts_/x-y_z.min.js", true)]
    [InlineData("cts_/with space.js", false)]
    [InlineData("cts_/ü.js", false)]
    [InlineData("cts_/a//b.js", false)]
    public async Task New_names_that_Dataverse_refuses_are_an_input_error(string name, bool valid)
    {
        Respond(published: [], drafts: [], members: []);
        var source = new WebResourceSource(_temp.Path, null, [File("a.js", name, 3, "var a;")], []);

        var preview = Service().PreviewAsync(source, "contoso_core", default, Ct);

        if (valid)
        {
            Assert.Single((await preview).Changes);
        }
        else
        {
            Assert.Contains($"'{name}'", (await Assert.ThrowsAsync<InputException>(() => preview)).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Changing_a_managed_web_resource_is_told()
    {
        var record = Record(ScriptId, Script, "var old;", managed: true);
        Respond([record], [record], [ScriptId]).Respond(HttpStatusCode.OK).Respond(HttpStatusCode.NoContent);

        await Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct);

        Assert.Contains(Script, Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_writes_nothing()
    {
        Respond(published: [], drafts: [], members: []);

        var result = await Service().PreviewAsync(ScriptWithResx(), "contoso_core", default, Ct);

        Assert.Equal(2, result.Changes.Count);
        Assert.All(_web.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task A_failed_publish_says_how_to_catch_up()
    {
        var record = Record(ScriptId, Script, "var old;");
        Respond([record], [record], [ScriptId]).Respond(HttpStatusCode.OK)
            .Respond(HttpStatusCode.BadRequest, """{ "error": { "code": "0x80040216", "message": "Broken." } }""");

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct));

        Assert.Equal((HttpStatusCode.BadRequest, "0x80040216"), (error.StatusCode, error.ErrorCode));
        Assert.EndsWith($"Broken. Publish them with: dv publish --web-resource \"{Script}\"", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_answer_counts_as_success_when_the_environment_shows_the_changes()
    {
        var old = Record(ScriptId, Script, "var old;");
        Respond([old], [old], [ScriptId]).Fail(new HttpRequestException("connection reset"));
        Respond([old], [Record(ScriptId, Script, "var a;")], [ScriptId], solution: false).Respond(HttpStatusCode.NoContent);

        var result = await Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct);

        Assert.Equal(WebResourceAction.Update, Assert.Single(result.Changes).Action);
        Assert.Contains("all changes were made", Assert.Single(_notices), StringComparison.Ordinal);
        Assert.EndsWith("/PublishXml", _web.Handler.Requests[^1].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_answer_is_an_error_when_the_changes_are_missing()
    {
        var old = Record(ScriptId, Script, "var old;");
        Respond([old], [old], [ScriptId]).Fail(new HttpRequestException("connection reset"));
        Respond([old], [old], [ScriptId], solution: false);

        var error = await Assert.ThrowsAsync<DataverseException>(() => Service().DeployAsync(OnlyScript(), "contoso_core", default, Ct));

        Assert.Contains("--dry-run", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreadable_dependencies_are_a_conflict()
    {
        string[] records = [Record(ScriptId, Script, "var a;", dependencies: "no xml"), Record(ResxId, Resx, "<root />", language: 1031)];
        Respond(records, records, [ScriptId, ResxId]);

        await Assert.ThrowsAsync<SchemaConflictException>(() => Service().DeployAsync(ScriptWithResx(), "contoso_core", default, Ct));
    }

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static string Record(
        string id, string name, string content, string? dependencies = null, int? language = null, string? displayName = null, bool managed = false) =>
        DraftResponses.Record(
            ("webresourceid", id), ("name", name), ("displayname", displayName), ("content", Base64(content)), ("languagecode", language),
            ("dependencyxml", dependencies), ("ismanaged", managed));

    private static List<(string Request, JsonElement Body)> Writes(RecordedRequest batch)
    {
        Assert.EndsWith("/$batch", batch.Uri.AbsolutePath, StringComparison.Ordinal);
        const string root = "https://contoso.crm4.dynamics.com/api/data/v9.2/";
        return [.. batch.Body!.Split("Content-ID: ").Skip(1).Select(part =>
        {
            var lines = part.Split("\r\n");
            var json = lines.FirstOrDefault(l => l.StartsWith('{'));
            return (
                lines[2].Replace(root, string.Empty, StringComparison.Ordinal).Replace(" HTTP/1.1", string.Empty, StringComparison.Ordinal),
                json is null ? default : JsonDocument.Parse(json).RootElement.Clone());
        })];
    }

    private WebResourceDeployService Service() => new(_web.CreateClient(), _notices.Add);

    // the solution, the published and the unpublished versions, the components, and the names of components that are not files
    private FakeHttpHandler Respond(string[] published, string[] drafts, string[] members, string[]? others = null, bool solution = true)
    {
        if (solution)
        {
            _web.Handler.Respond(HttpStatusCode.OK, $$"""
                { "value": [{ "solutionid": "{{SchemaFixtures.SolutionId}}", "uniquename": "contoso_core", "version": "1.0.0.0", "ismanaged": false,
                  "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "customizationprefix": "cts" } }] }
                """);
        }

        _web.Handler
            .Respond(HttpStatusCode.OK, DraftResponses.Page(published))
            .Respond(HttpStatusCode.OK, DraftResponses.Page(drafts))
            .Respond(HttpStatusCode.OK, DraftResponses.Page([.. members.Select(id => DraftResponses.Record(("objectid", id)))]));
        return others is null ? _web.Handler : _web.Handler.Respond(HttpStatusCode.OK, DraftResponses.Page(others));
    }

    private WebResourceSource OnlyScript() => new(_temp.Path, null, [File("account.js", Script, 3, "var a;")], []);

    private WebResourceSource ScriptWithResx() => new(
        _temp.Path,
        null,
        [
            File("account.js", Script, 3, "var a;") with { DisplayName = "Account form", LanguageFiles = [Resx] },
            File("account.1031.resx", Resx, 12, "<root />") with { Language = 1031 },
        ],
        []);

    private WebResourceFile File(string file, string name, int type, string content)
    {
        System.IO.File.WriteAllText(_temp.Combine(file), content);
        return new WebResourceFile { Name = name, Path = _temp.Combine(file), Type = type };
    }
}
