using System.Net;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.TypeScript;
using static CrmGuys.Dataverse.Core.Tests.Support.DraftResponses;

namespace CrmGuys.Dataverse.Core.Tests.TypeScript;

public sealed class TypeScriptServiceTests : IDisposable
{
    private const string AccountId = "30000000-0000-0000-0000-000000000001";
    private const string FormId = "40000000-0000-0000-0000-000000000001";

    private readonly WebApiHarness _web = new();
    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        _web.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Output => _temp.Combine("typings");

    [Fact]
    public async Task Reads_the_tables_of_a_solution_in_the_given_language()
    {
        RespondAccount();

        var result = await Service().GenerateAsync(Settings(1031) with { Solutions = ["contoso_core"], Tables = [] }, preview: false, Ct);

        Assert.Equal((1031, 1), (result.Language, result.Tables));
        // the choice and the form have a German text; the second option only an English one, the base language
        Assert.Equal("declare const enum account_industrycode {\n  Handel = 1,\n  Other = 2,\n}\n", Read("_internal/Enum/account_industrycode.d.ts"));
        Assert.Contains("interface Firma extends", Read("Form/account/Main/Firma.d.ts"), StringComparison.Ordinal);
        Assert.Contains("industrycode?: account_industrycode | null;", Read("Web/account.d.ts"), StringComparison.Ordinal);
        Assert.DoesNotContain("yominame", Read("Web/account.d.ts"), StringComparison.Ordinal);
        Assert.DoesNotContain("entityimage", Read("Web/account.d.ts"), StringComparison.Ordinal);
        Assert.Contains("formactivationstate eq 1", Uri.UnescapeDataString(_web.Handler.Requests.Single(r => r.Uri.AbsolutePath.EndsWith("/systemforms", StringComparison.Ordinal)).Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Writes_only_what_changed_and_deletes_what_is_gone()
    {
        RespondAccount();
        await Service().GenerateAsync(Settings(1031) with { Solutions = ["contoso_core"], Tables = [] }, preview: false, Ct);
        Write("Web/old.d.ts", "gone");
        Write("Form/account/Main/Firma.d.ts", "changed");
        Write("Web/account.d.ts", Read("Web/account.d.ts").Replace("\n", "\r\n", StringComparison.Ordinal));
        Write("own.d.ts", "stays");
        RespondAccount();

        var preview = await Service().GenerateAsync(Settings(1031) with { Solutions = ["contoso_core"], Tables = [] }, preview: true, Ct);

        Assert.Equal(["typings/Form/account/Main/Firma.d.ts"], preview.Updated);
        Assert.Equal(["typings/Web/old.d.ts"], preview.Deleted);
        Assert.Empty(preview.Created);
        Assert.Equal("changed", Read("Form/account/Main/Firma.d.ts"));
        RespondAccount();

        await Service().GenerateAsync(Settings(1031) with { Solutions = ["contoso_core"], Tables = [] }, preview: false, Ct);

        Assert.False(File.Exists(Path.Combine(Output, "Web", "old.d.ts")));
        Assert.Contains("interface Firma extends", Read("Form/account/Main/Firma.d.ts"), StringComparison.Ordinal);
        Assert.Contains("\r\n", Read("Web/account.d.ts"), StringComparison.Ordinal);
        Assert.Equal("stays", Read("own.d.ts"));
    }

    [Fact]
    public async Task Writes_XrmQuery_and_the_base_class_to_the_folders_given()
    {
        var jsLib = _temp.CreateDirectory("dist", "lib");
        await File.WriteAllTextAsync(Path.Combine(jsLib, "other.js"), "stays", Ct);
        RespondAccount();

        var result = await Service().GenerateAsync(LibrarySettings(jsLib), preview: false, Ct);

        string[] expected = ["dist/lib/dg.xrmquery.web.js", "dist/lib/dg.xrmquery.web.min.js", "src/lib/formscript.ts"];
        Assert.Equal(expected, result.Created.Where(name => !name.StartsWith("typings/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Contains("/api/data/v9.2/", await File.ReadAllTextAsync(Path.Combine(jsLib, "dg.xrmquery.web.min.js"), Ct), StringComparison.Ordinal);
        Assert.Contains("abstract class FormScript", await File.ReadAllTextAsync(_temp.Combine("src", "lib", "formscript.ts"), Ct), StringComparison.Ordinal);
        Assert.Equal("stays", await File.ReadAllTextAsync(Path.Combine(jsLib, "other.js"), Ct));
    }

    [Fact]
    public async Task Keeps_the_promise_version_of_XrmQuery_up_to_date_when_a_project_has_it()
    {
        var jsLib = _temp.CreateDirectory("lib");
        await File.WriteAllTextAsync(Path.Combine(jsLib, "dg.xrmquery.web.promise.min.js"), "old", Ct);
        RespondAccount();

        var result = await Service().GenerateAsync(LibrarySettings(jsLib), preview: false, Ct);

        Assert.Equal(["lib/dg.xrmquery.web.promise.min.js"], result.Updated);
        Assert.Equal(
            await File.ReadAllTextAsync(Path.Combine(jsLib, "dg.xrmquery.web.min.js"), Ct),
            await File.ReadAllTextAsync(Path.Combine(jsLib, "dg.xrmquery.web.promise.min.js"), Ct));
    }

    [Fact]
    public async Task A_table_that_does_not_exist_is_an_input_error()
    {
        RespondStart();

        var error = await Assert.ThrowsAsync<InputException>(() => Service().GenerateAsync(Settings(null) with { Tables = ["account", "cts_missing"] }, preview: false, Ct));

        Assert.Contains("cts_missing", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("XDT", false)]
    [InlineData("My Types", true)]
    public async Task Settings_are_checked_before_the_first_request(string ns, bool withTable)
    {
        var settings = Settings(null) with { Namespace = ns, Tables = withTable ? ["account"] : [] };

        await Assert.ThrowsAsync<InputException>(() => Service().GenerateAsync(settings, preview: false, Ct));

        Assert.Empty(_web.Handler.Requests);
    }

    [Fact]
    public void Settings_come_from_the_section_typescript()
    {
        File.WriteAllText(_temp.Combine(DvSyncFile.Name), """
            { "webresources": { "files": [] },
              // the types of the project
              "typescript": { "output": "types\\gen", "language": 1031, "solutions": ["contoso_core"], "tables": ["Account"], "namespace": "", "jslib": "dist/lib", "tslib": "src/lib" } }
            """);

        var settings = TypeScriptSettings.Read(null, _temp.Path);

        Assert.Equal((_temp.Path, _temp.Combine("types", "gen"), 1031, string.Empty), (settings.Directory, settings.Output, settings.Language, settings.Namespace));
        Assert.Equal((_temp.Combine("dist", "lib"), _temp.Combine("src", "lib")), (settings.JsLib, settings.TsLib));
        Assert.Equal(["contoso_core"], settings.Solutions);
        Assert.Equal(["Account"], settings.Tables);
    }

    [Fact]
    public void An_unknown_setting_is_an_input_error()
    {
        File.WriteAllText(_temp.Combine(DvSyncFile.Name), """{ "typescript": { "entities": ["account"] } }""");

        Assert.Contains("typescript.entities", Assert.Throws<InputException>(() => TypeScriptSettings.Read(null, _temp.Path)).Message, StringComparison.Ordinal);
        Assert.Throws<InputException>(() => TypeScriptSettings.Read("missing", _temp.Path));
    }

    [Fact]
    public void Init_adds_the_section_and_keeps_the_rest()
    {
        var path = _temp.Combine(DvSyncFile.Name);
        File.WriteAllText(path, """{ "solution": "contoso_core", "webresources": { "files": [{ "uniquename": "cts_/ü.js", "file": "ü.js" }] } }""");

        TypeScriptSettings.AddTo(_temp.Path, "contoso_core", 1031);

        var settings = TypeScriptSettings.Read(null, _temp.Path);
        Assert.Equal((_temp.Combine("typings", "XRM"), 1031), (settings.Output, settings.Language));
        Assert.Equal(["contoso_core"], settings.Solutions);
        Assert.Contains("\"uniquename\": \"cts_/ü.js\"", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Throws<InputException>(() => TypeScriptSettings.AddTo(_temp.Path, null, null));
    }

    [Fact]
    public void Init_does_not_drop_comments()
    {
        var path = _temp.Combine(DvSyncFile.Name);
        File.WriteAllText(path, "{ // mine\n }");

        var error = Assert.Throws<InputException>(() => TypeScriptSettings.AddTo(_temp.Path, null, null));

        Assert.Contains("\"typescript\": {", error.Message, StringComparison.Ordinal);
        Assert.Contains("// mine", File.ReadAllText(path), StringComparison.Ordinal);
    }

    private static string Label(params (int Language, string Text)[] texts) =>
        $$"""{ "LocalizedLabels": [ {{string.Join(", ", texts.Select(t => $$"""{ "Label": "{{t.Text}}", "LanguageCode": {{t.Language}} }"""))}} ] }""";

    private TypeScriptSettings Settings(int? language) => new() { Directory = _temp.Path, Output = Output, Language = language, Tables = ["account"] };

    private TypeScriptSettings LibrarySettings(string jsLib) =>
        Settings(1031) with { Solutions = ["contoso_core"], Tables = [], JsLib = jsLib, TsLib = _temp.Combine("src", "lib") };

    private TypeScriptService Service() => new(new EnvironmentReader(_web.CreateClient()) { Parallelism = 1 });

    private string Read(string name) => File.ReadAllText(Path.Combine(Output, name));

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(Output, name), content);

    private FakeHttpHandler RespondStart() => _web.Handler
        .Respond(HttpStatusCode.OK, Page("""{ "languagecode": 1033 }"""))
        .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [1033, 1031] }""")
        .Respond(HttpStatusCode.OK, """{ "LocaleIds": [1033, 1031] }""")
        .Respond(HttpStatusCode.OK, Page($$"""{ "MetadataId": "{{AccountId}}", "LogicalName": "account", "SchemaName": "Account", "EntitySetName": "accounts" }"""));

    private void RespondAccount() => RespondStart()
        .Respond(HttpStatusCode.OK, Page($$"""
            { "solutionid": "{{SchemaFixtures.SolutionId}}", "uniquename": "contoso_core", "version": "1.0.0.0", "ismanaged": false,
              "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "customizationprefix": "cts" } }
            """))
        .Respond(HttpStatusCode.OK, Page($$"""{ "objectid": "{{AccountId}}" }"""))
        .Respond(HttpStatusCode.OK, $$"""
            { "MetadataId": "{{AccountId}}", "LogicalName": "account", "SchemaName": "Account", "EntitySetName": "accounts", "PrimaryIdAttribute": "accountid",
              "IsCustomizable": { "Value": true }, "OneToManyRelationships": [], "ManyToOneRelationships": [], "ManyToManyRelationships": [] }
            """)
        .Respond(HttpStatusCode.OK, Page(
            """{ "LogicalName": "accountid", "AttributeType": "Uniqueidentifier", "IsValidForCreate": true }""",
            """{ "LogicalName": "industrycode", "AttributeType": "Picklist", "IsValidForCreate": true, "IsValidForUpdate": true }""",
            """{ "LogicalName": "industrycodename", "AttributeType": "Virtual", "AttributeOf": "industrycode" }""",
            """{ "LogicalName": "entityimage", "AttributeType": "Virtual", "AttributeTypeName": { "Value": "ImageType" } }""",
            """{ "LogicalName": "yominame", "AttributeType": "String" }"""))
        .Respond(HttpStatusCode.OK, Page($$"""
            { "LogicalName": "industrycode", "OptionSet": { "Name": "account_industrycode", "Options": [
              { "Value": 2, "Label": {{Label((1033, "Other"))}} }, { "Value": 1, "Label": {{Label((1033, "Retail"), (1031, "Handel"))}} } ] } }
            """))
        .Respond(HttpStatusCode.OK, Page($$"""{ "formid": "{{FormId}}", "name": "Company", "type": 2, "objecttypecode": "account", "formxml": "<form />" }"""))
        .Respond(HttpStatusCode.OK, $$"""{ "Label": {{Label((1033, "Company"), (1031, "Firma"))}} }""")
        .Respond(HttpStatusCode.OK, Page())
        .Respond(HttpStatusCode.OK, Page())
        .Respond(HttpStatusCode.OK, Page());
}
