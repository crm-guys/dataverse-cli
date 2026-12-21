using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class SolutionCommandTests : IDisposable
{
    private const string FormId = "66666666-6666-6666-6666-666666666666";
    private const string TableId = "33333333-3333-3333-3333-333333333333";
    private const string UnknownId = "44444444-4444-4444-4444-444444444444";

    private const string PublisherJson =
        """{ "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso", "customizationprefix": "cts", "customizationoptionvalueprefix": 12345, "description": null }""";

    private readonly DvHarness _dv = new();

    public SolutionCommandTests()
    {
        _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com").GetAwaiter().GetResult();
        _dv.SignInAsync().GetAwaiter().GetResult();
    }

    public void Dispose() => _dv.Dispose();

    private static string SolutionJson(string uniqueName = "contoso_core", string version = "1.2.3.4", bool managed = false) =>
        $$"""
        {
          "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "{{uniqueName}}", "friendlyname": "Contoso Core",
          "version": "{{version}}", "ismanaged": {{(managed ? "true" : "false")}}, "description": null, "publisherid": {{PublisherJson}}
        }
        """;

    private static string Page(params string[] items) => $$"""{ "value": [ {{string.Join(", ", items)}} ] }""";

    [Fact]
    public async Task List_writes_solutions_with_their_publisher()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()));

        var json = (await _dv.RunOkAsync("solution", "list", "--json")).Json();

        var solution = Assert.Single(json.GetProperty("solutions").EnumerateArray());
        Assert.Equal("contoso_core", solution.GetProperty("uniqueName").GetString());
        Assert.Equal("1.2.3.4", solution.GetProperty("version").GetString());
        Assert.False(solution.GetProperty("isManaged").GetBoolean());
        Assert.Equal("cts", solution.GetProperty("publisher").GetProperty("prefix").GetString());
        Assert.Contains("ismanaged eq false", Uri.UnescapeDataString(_dv.Http.Requests[0].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_include_managed_drops_the_managed_filter()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        await _dv.RunOkAsync("solution", "list", "--include-managed");

        Assert.DoesNotContain("ismanaged eq", Uri.UnescapeDataString(_dv.Http.Requests[0].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_filters_by_name_and_publisher()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()));

        var json = (await _dv.RunOkAsync("solution", "list", "--name", "core", "--publisher", "contoso", "--json")).Json();

        Assert.Equal("contoso_core", Assert.Single(json.GetProperty("solutions").EnumerateArray()).GetProperty("uniqueName").GetString());
        var query = Uri.UnescapeDataString(_dv.Http.Requests[0].Uri.Query);
        Assert.Contains("(contains(uniquename,'core') or contains(friendlyname,'core'))", query, StringComparison.Ordinal);
        Assert.Contains("publisherid/uniquename eq 'contoso'", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_without_a_match_writes_an_empty_list()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var json = (await _dv.RunOkAsync("solution", "list", "--name", "missing", "--json")).Json();

        Assert.Empty(json.GetProperty("solutions").EnumerateArray());
    }

    [Fact]
    public async Task List_fails_for_an_unknown_publisher()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page()).Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("solution", "list", "--publisher", "contsoo", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Publisher 'contsoo' does not exist", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--name", "cts_*")]
    [InlineData("--name", "core?")]
    [InlineData("--name", "")]
    [InlineData("--publisher", " ")]
    public async Task List_rejects_wildcards_and_empty_values_without_sending_anything(string option, string value)
    {
        var result = await _dv.RunAsync("solution", "list", option, value);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains(option, result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Select_stores_the_solution_and_its_publisher_in_the_profile()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()));

        var json = (await _dv.RunOkAsync("solution", "select", "contoso_core", "--json")).Json();

        var profile = new ProfileStore(_dv.Home).Get("dev");
        Assert.Equal(new ProfileSolution("contoso_core", Guid.Parse("22222222-2222-2222-2222-222222222222")), profile.Solution);
        Assert.Equal(new ProfilePublisher("contoso", Guid.Parse("11111111-1111-1111-1111-111111111111"), "cts"), profile.Publisher);
        Assert.Equal("contoso_core", json.GetProperty("profile").GetProperty("solution").GetProperty("uniqueName").GetString());
    }

    [Fact]
    public async Task Select_refuses_a_managed_solution()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson(managed: true)));

        var result = await _dv.RunAsync("solution", "select", "contoso_core");

        Assert.Equal(2, result.ExitCode);
        Assert.Null(new ProfileStore(_dv.Home).Get("dev").Solution);
    }

    [Fact]
    public async Task Select_of_an_unknown_solution_fails_and_leaves_the_profile_alone()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("solution", "select", "missing", "--json");

        Assert.Equal(1, result.ExitCode);
        Assert.Equal("dataverse", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Null(new ProfileStore(_dv.Home).Get("dev").Solution);
    }

    [Fact]
    public async Task Create_uses_the_profile_publisher()
    {
        await SelectCoreAsync();
        _dv.Http.Respond(HttpStatusCode.OK, Page(PublisherJson)).Respond(HttpStatusCode.Created, SolutionJson("contoso_web", "2.0.0.0"));

        var json = (await _dv.RunOkAsync(
            "solution", "create", "--unique-name", "contoso_web", "--display-name", "Contoso Web", "--version", "2.0", "--json")).Json();

        Assert.Equal("contoso_web", json.GetProperty("solution").GetProperty("uniqueName").GetString());
        Assert.Contains("uniquename eq 'contoso'", Uri.UnescapeDataString(_dv.Http.Requests[1].Uri.Query), StringComparison.Ordinal);
        using var body = JsonDocument.Parse(_dv.Http.Requests[2].Body!);
        Assert.Equal("2.0.0.0", body.RootElement.GetProperty("version").GetString());
        Assert.Equal("/publishers(11111111-1111-1111-1111-111111111111)", body.RootElement.GetProperty("publisherid@odata.bind").GetString());
    }

    [Fact]
    public async Task Create_without_any_publisher_is_a_usage_error()
    {
        var result = await _dv.RunAsync("solution", "create", "--unique-name", "contoso_web", "--display-name", "Contoso Web");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--publisher", result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Create_with_an_unknown_publisher_fails()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("solution", "create", "--unique-name", "contoso_web", "--display-name", "Web", "--publisher", "nobody");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Publisher 'nobody' does not exist", result.Error, StringComparison.Ordinal);
        Assert.Single(_dv.Http.Requests);
    }

    [Fact]
    public async Task Version_get_uses_the_profile_solution_unless_one_is_given()
    {
        await SelectCoreAsync();
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson())).Respond(HttpStatusCode.OK, Page(SolutionJson("other", "3.0.0.0")));

        var fromProfile = (await _dv.RunOkAsync("solution", "version", "get", "--json")).Json();
        var text = (await _dv.RunOkAsync("solution", "version", "get", "--solution", "other")).Output;

        Assert.Equal("1.2.3.4", fromProfile.GetProperty("version").GetString());
        Assert.Contains("uniquename eq 'contoso_core'", Uri.UnescapeDataString(_dv.Http.Requests[1].Uri.Query), StringComparison.Ordinal);
        Assert.Contains("uniquename eq 'other'", Uri.UnescapeDataString(_dv.Http.Requests[2].Uri.Query), StringComparison.Ordinal);
        Assert.Equal("3.0.0.0", text.Trim());
    }

    [Fact]
    public async Task Version_commands_without_any_solution_are_usage_errors()
    {
        var result = await _dv.RunAsync("solution", "version", "get");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("dv solution select", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Version_set_patches_the_new_version()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson())).Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("solution", "version", "set", "2.1", "--solution", "contoso_core", "--json")).Json();

        Assert.Equal("contoso_core", json.GetProperty("uniqueName").GetString());
        Assert.Equal("1.2.3.4", json.GetProperty("previousVersion").GetString());
        Assert.Equal("2.1.0.0", json.GetProperty("version").GetString());
        Assert.Equal("""{"version":"2.1.0.0"}""", _dv.Http.Requests[1].Body);
    }

    [Theory]
    [InlineData("set", "1.x")]
    [InlineData("set", "1")]
    [InlineData("increment", "patch")]
    public async Task Invalid_version_arguments_are_usage_errors_and_nothing_is_sent(string command, string value)
    {
        var result = await _dv.RunAsync("solution", "version", command, value, "--solution", "contoso_core", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Version_increment_increments_the_given_part()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson())).Respond(HttpStatusCode.NoContent);

        var output = (await _dv.RunOkAsync("solution", "version", "increment", "Build", "--solution", "contoso_core")).Output;

        Assert.Contains("1.2.3.4 -> 1.2.4.0", output, StringComparison.Ordinal);
        Assert.Equal("""{"version":"1.2.4.0"}""", _dv.Http.Requests[1].Body);
    }

    [Fact]
    public async Task List_components_writes_tables_with_their_parts_nested()
    {
        RespondWithTableAndForm();

        var json = (await _dv.RunOkAsync("solution", "list-components", "--solution", "contoso_core", "--json")).Json();

        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
        var components = json.GetProperty("components").EnumerateArray().ToList();
        var table = components[0];
        Assert.Equal("table", table.GetProperty("type").GetString());
        Assert.Equal(1, table.GetProperty("componentType").GetInt32());
        Assert.Equal("account", table.GetProperty("name").GetString());
        Assert.Equal("Account", table.GetProperty("displayName").GetString());
        Assert.Equal("shell", table.GetProperty("behavior").GetString());
        var form = Assert.Single(table.GetProperty("components").EnumerateArray());
        Assert.Equal("form", form.GetProperty("type").GetString());
        Assert.Equal(FormId, form.GetProperty("id").GetString());
        Assert.Equal("Information", form.GetProperty("name").GetString());
        Assert.False(form.TryGetProperty("displayName", out _));
        Assert.False(form.TryGetProperty("behavior", out _));
        Assert.False(form.TryGetProperty("components", out _));
        var unknown = components[1];
        Assert.Equal(JsonValueKind.Null, unknown.GetProperty("type").ValueKind);
        Assert.Equal(12345, unknown.GetProperty("componentType").GetInt32());
        Assert.Equal(JsonValueKind.Null, unknown.GetProperty("name").ValueKind);
    }

    [Fact]
    public async Task List_components_writes_one_row_per_component_with_its_parent()
    {
        RespondWithTableAndForm();

        var output = (await _dv.RunOkAsync("solution", "list-components", "--solution", "contoso_core")).Output;

        var rows = output.TrimEnd().Split('\n').Select(line => Regex.Split(line.Trim(), " {2,}")).ToList();
        Assert.Equal(["TYPE", "NAME", "PARENT", "BEHAVIOR", "ID"], rows[0]);
        Assert.Equal(["table", "account", "shell", TableId], rows[1]);
        Assert.Equal(["form", "Information", "account", FormId], rows[2]);
        Assert.Equal(["12345", UnknownId], rows[3]);
        Assert.Equal(4, rows.Count);
    }

    [Fact]
    public async Task List_components_says_when_no_component_has_the_type()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page());

        var output = (await _dv.RunOkAsync("solution", "list-components", "--solution", "contoso_core", "--type", "webResource")).Output;

        Assert.Equal("Solution 'contoso_core' holds no components of type 'webResource'.", output.Trim());
    }

    [Fact]
    public async Task List_components_refuses_an_unknown_type()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page());

        var result = await _dv.RunAsync("solution", "list-components", "--solution", "contoso_core", "--type", "formx", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Add_component_adds_a_form_with_its_table_as_a_shell()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page($$"""{ "formid": "{{FormId}}", "name": "Information", "objecttypecode": "account" }"""))
            .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}")
            .Respond(HttpStatusCode.OK, "{}");

        var json = (await _dv.RunOkAsync("solution", "add-component", "--form", FormId, "--solution", "contoso_core", "--json")).Json();

        var component = json.GetProperty("component");
        Assert.Equal("form", component.GetProperty("kind").GetString());
        Assert.Equal(FormId, component.GetProperty("id").GetString());
        Assert.Equal("Information", component.GetProperty("name").GetString());
        Assert.Equal("account", component.GetProperty("table").GetString());
        Assert.True(json.GetProperty("addedToSolution").GetBoolean());
        Assert.True(json.GetProperty("tableAddedToSolution").GetBoolean());
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
        Assert.Equal(2, _dv.Http.Requests.Count(r => r.Method == HttpMethod.Post));
    }

    [Fact]
    public async Task Add_component_says_when_the_solution_holds_it_already()
    {
        await SelectCoreAsync();
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page("""{ "webresourceid": "88888888-8888-8888-8888-888888888888", "name": "cts_/main.js" }"""))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "99999999-9999-9999-9999-999999999999" }"""));

        var output = (await _dv.RunOkAsync("solution", "add-component", "--web-resource", "cts_/main.js")).Output;

        Assert.Equal("Solution 'contoso_core' holds web resource 'cts_/main.js' already; left it unchanged.", output.Trim());
        Assert.Contains("uniquename eq 'contoso_core'", Uri.UnescapeDataString(_dv.Http.Requests[1].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_component_describes_a_table_shell()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}");

        var output = (await _dv.RunOkAsync("solution", "add-component", "--table", "account", "--solution", "contoso_core")).Output;

        Assert.Equal(
            "Added table 'account' to solution 'contoso_core' as a shell, without its columns, forms, views or properties.",
            output.Trim());
    }

    [Fact]
    public async Task Add_component_adds_a_column_with_its_table_as_a_shell()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page("""{ "LogicalName": "createdon", "MetadataId": "55555555-5555-5555-5555-555555555555" }"""))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}")
            .Respond(HttpStatusCode.OK, "{}");

        var output = (await _dv.RunOkAsync("solution", "add-component", "--table", "account", "--column", "createdon", "--solution", "contoso_core")).Output;

        Assert.Equal(
            """
            Added table 'account' to solution 'contoso_core' as a shell, without its columns, forms, views or properties.
            Added column 'createdon' of table 'account' to solution 'contoso_core'.
            """,
            output.Trim().ReplaceLineEndings("\n"));
        Assert.Equal(2, _dv.Http.Requests.Count(r => r.Method == HttpMethod.Post));
    }

    [Fact]
    public async Task Add_component_column_json_names_the_kind_and_table()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(SchemaResponses.Table("account", custom: false)))
            .Respond(HttpStatusCode.OK, Page("""{ "LogicalName": "createdon", "MetadataId": "55555555-5555-5555-5555-555555555555" }"""))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "99999999-9999-9999-9999-999999999999" }"""));

        var json = (await _dv.RunOkAsync("solution", "add-component", "--table", "account", "--column", "createdon", "--solution", "contoso_core", "--json")).Json();

        var component = json.GetProperty("component");
        Assert.Equal("column", component.GetProperty("kind").GetString());
        Assert.Equal("createdon", component.GetProperty("name").GetString());
        Assert.Equal("account", component.GetProperty("table").GetString());
        Assert.False(json.GetProperty("addedToSolution").GetBoolean());
        Assert.False(json.GetProperty("tableAddedToSolution").GetBoolean());
    }

    [Fact]
    public async Task Add_component_column_needs_its_table()
    {
        var result = await _dv.RunAsync("solution", "add-component", "--column", "createdon", "--solution", "contoso_core", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--column needs --table", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Add_component_refuses_a_managed_solution()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson(managed: true)));

        var result = await _dv.RunAsync("solution", "add-component", "--table", "account", "--solution", "contoso_core", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("is managed", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Single(_dv.Http.Requests);
    }

    [Theory]
    [InlineData]
    [InlineData("--form", FormId, "--table", "account")]
    [InlineData("--form", FormId, "--table", "account", "--column", "createdon")]
    [InlineData("--form", "not-a-guid")]
    [InlineData("--include-required")]
    public async Task Add_component_needs_exactly_one_valid_component(params string[] options)
    {
        var result = await _dv.RunAsync(["solution", "add-component", "--solution", "contoso_core", .. options, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    private void RespondWithTableAndForm() =>
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()))
            .Respond(HttpStatusCode.OK, Page(
                $$"""{ "solutioncomponentid": "10000000-0000-0000-0000-000000000001", "componenttype": 1, "objectid": "{{TableId}}", "rootcomponentbehavior": 2 }""",
                $$"""
                { "solutioncomponentid": "10000000-0000-0000-0000-000000000002", "componenttype": 60, "objectid": "{{FormId}}",
                  "rootsolutioncomponentid": "10000000-0000-0000-0000-000000000001" }
                """,
                $$"""{ "solutioncomponentid": "10000000-0000-0000-0000-000000000003", "componenttype": 12345, "objectid": "{{UnknownId}}" }"""))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page($$"""{ "LogicalName": "account", "MetadataId": "{{TableId}}", "DisplayName": { "UserLocalizedLabel": { "Label": "Account" } } }"""))
            .Respond(HttpStatusCode.OK, Page("""{ "LogicalName": "systemform", "EntitySetName": "systemforms", "PrimaryIdAttribute": "formid", "PrimaryNameAttribute": "name" }"""))
            .Respond(HttpStatusCode.OK, Page($$"""{ "formid": "{{FormId}}", "name": "Information" }"""));

    private async Task SelectCoreAsync()
    {
        _dv.Http.Respond(HttpStatusCode.OK, Page(SolutionJson()));
        await _dv.RunOkAsync("solution", "select", "contoso_core");
    }
}
