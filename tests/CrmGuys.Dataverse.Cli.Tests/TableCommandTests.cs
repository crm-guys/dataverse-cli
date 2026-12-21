using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class TableCommandTests : IDisposable
{
    private static readonly string[] CreateProject =
    [
        "table", "create", "--schema-name", "cts_project", "--display-name", "Project|1031=Projekt",
        "--plural-name", "Projects", "--primary-column-display-name", "Name",
    ];

    private readonly DvHarness _dv = new();

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Create_adds_the_table_to_the_profiles_solution_and_writes_it_as_json()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page())
            .RespondCreated("EntityDefinitions", TableId)
            .Respond(HttpStatusCode.OK, Table());

        var json = (await _dv.RunOkAsync([.. CreateProject, "--ownership", "organization", "--json"])).Json();

        Assert.True(json.GetProperty("created").GetBoolean());
        Assert.False(json.GetProperty("addedToSolution").GetBoolean());
        Assert.Equal("contoso_core", json.GetProperty("solution").GetString());
        Assert.Equal("cts_project", json.GetProperty("table").GetProperty("logicalName").GetString());
        Assert.Equal("cts_projects", json.GetProperty("table").GetProperty("entitySetName").GetString());
        Assert.Contains("uniquename eq 'contoso_core'", Uri.UnescapeDataString(_dv.Http.Requests[0].Uri.Query), StringComparison.Ordinal);
        var post = _dv.Http.Requests[4];
        Assert.Equal("contoso_core", post.Header("MSCRM.SolutionUniqueName"));
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal("OrganizationOwned", body.GetProperty("OwnershipType").GetString());
        Assert.Equal(2, body.GetProperty("DisplayName").GetProperty("LocalizedLabels").GetArrayLength());
    }

    [Fact]
    public async Task Create_writes_unprefixed_labels_in_the_profiles_language()
    {
        await CreateProfileWithSolutionAsync(_dv, language: 1031);
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page())
            .RespondCreated("EntityDefinitions", TableId)
            .Respond(HttpStatusCode.OK, Table());

        await _dv.RunOkAsync(
            "table", "create", "--schema-name", "cts_project", "--display-name", "Projekt|1033=Project",
            "--plural-name", "Projekte|1033=Projects", "--primary-column-display-name", "Name|1033=Name");

        var labels = JsonDocument.Parse(_dv.Http.Requests[4].Body!).RootElement.GetProperty("DisplayName").GetProperty("LocalizedLabels");
        Assert.Contains(labels.EnumerateArray(), l => l.GetProperty("LanguageCode").GetInt32() == 1031 && l.GetProperty("Label").GetString() == "Projekt");
    }

    [Fact]
    public async Task Create_in_the_profiles_language_fails_without_a_base_language_label()
    {
        await CreateProfileWithSolutionAsync(_dv, language: 1031);
        _dv.Http.RespondSchemaContext();

        var result = await _dv.RunAsync([.. CreateProject[..4], "--display-name", "Projekt", "--plural-name", "Projekte", "--primary-column-display-name", "Name", "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("|1033=", result.Json().GetProperty("error").GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(3, _dv.Http.Requests.Count);
    }

    [Fact]
    public async Task The_solution_and_language_options_override_the_profile()
    {
        await CreateProfileWithSolutionAsync(_dv, language: 1031);
        _dv.Http.RespondSchemaContext("contoso_other")
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }"""));

        var json = (await _dv.RunOkAsync([.. CreateProject, "--solution", "contoso_other", "--language", "1033", "--json"])).Json();

        Assert.False(json.GetProperty("created").GetBoolean());
        Assert.Equal("contoso_other", json.GetProperty("solution").GetString());
        Assert.Contains("uniquename eq 'contoso_other'", Uri.UnescapeDataString(_dv.Http.Requests[0].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_of_an_existing_table_says_so()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.OK, Page(Table()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}");

        var result = await _dv.RunOkAsync(CreateProject);

        Assert.Contains("exists already; left it unchanged and added it to solution 'contoso_core'", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_without_a_solution_is_a_usage_error()
    {
        await _dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com");
        await _dv.SignInAsync();

        var result = await _dv.RunAsync(CreateProject);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("has no solution", result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Create_without_a_profile_needs_the_solution_option()
    {
        _dv.EnvironmentVariables["DV_ENVIRONMENT_URL"] = "https://contoso.crm4.dynamics.com";
        _dv.EnvironmentVariables["DV_TENANT_ID"] = DvHarness.Tenant;
        _dv.EnvironmentVariables["DV_CLIENT_ID"] = "44444444-4444-4444-4444-444444444444";
        _dv.EnvironmentVariables["DV_CLIENT_SECRET"] = "secret";

        var result = await _dv.RunAsync(CreateProject);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Pass --solution", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--display-name", "Project|Projekt")]
    [InlineData("--display-name", "Project|1031=Projekt|1031=Vorhaben")]
    [InlineData("--ownership", "team")]
    public async Task Invalid_options_are_usage_errors_before_any_request(string option, string value)
    {
        await CreateProfileWithSolutionAsync(_dv);

        var result = await _dv.RunAsync([.. CreateProject, option, value, "--json"]);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal("usage", result.Json().GetProperty("error").GetProperty("kind").GetString());
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Create_refuses_a_schema_name_without_the_publishers_prefix()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.RespondSchemaContext();

        var result = await _dv.RunAsync([.. CreateProject.Select(a => a == "cts_project" ? "fab_project" : a)]);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("must start with 'cts_'", result.Error, StringComparison.Ordinal);
        Assert.All(_dv.Http.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Delete_without_yes_fails_where_nobody_can_answer()
    {
        await CreateProfileWithSolutionAsync(_dv);

        var result = await _dv.RunAsync("table", "delete", "cts_project");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("--yes", result.Error, StringComparison.Ordinal);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Delete_with_yes_deletes_the_table()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table())).Respond(HttpStatusCode.NoContent);

        var json = (await _dv.RunOkAsync("table", "delete", "cts_project", "--yes", "--json")).Json();

        Assert.True(json.GetProperty("deleted").GetBoolean());
        Assert.Equal("cts_project", json.GetProperty("table").GetString());
        Assert.Equal(HttpMethod.Delete, _dv.Http.Requests[1].Method);
    }

    [Fact]
    public async Task Delete_asks_on_a_terminal()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Prompter.Answer("y");
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table())).Respond(HttpStatusCode.NoContent);

        await _dv.RunOkAsync("table", "delete", "cts_project");

        Assert.Contains("cts_project", Assert.Single(_dv.Prompter.Questions), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Declining_the_question_deletes_nothing()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Prompter.Answer("n");

        var result = await _dv.RunAsync("table", "delete", "cts_project");

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(_dv.Http.Requests);
    }

    [Fact]
    public async Task Delete_of_a_missing_table_succeeds()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page());

        var json = (await _dv.RunOkAsync("table", "delete", "cts_project", "--yes", "--json")).Json();

        Assert.False(json.GetProperty("deleted").GetBoolean());
    }

    [Fact]
    public async Task Metadata_writes_the_table_and_its_columns()
    {
        await CreateProfileWithSolutionAsync(_dv);
        const string Metadata = """
            { "LogicalName": "cts_project", "SchemaName": "cts_project", "EntitySetName": "cts_projects", "MetadataId": "33333333-3333-3333-3333-333333333333",
              "PrimaryIdAttribute": "cts_projectid", "PrimaryNameAttribute": "cts_projectname", "IsCustomEntity": true, "OwnershipType": "UserOwned",
              "DisplayName": { "UserLocalizedLabel": { "Label": "Project", "LanguageCode": 1033 } },
              "Attributes": [ { "LogicalName": "cts_projectname", "SchemaName": "cts_projectname", "AttributeTypeName": { "Value": "StringType" },
                                "RequiredLevel": { "Value": "None" }, "IsCustomAttribute": true, "IsValidForCreate": true, "IsValidForUpdate": true } ] }
            """;
        _dv.Http
            .Respond(HttpStatusCode.OK, Page(Table())).Respond(HttpStatusCode.OK, Metadata)
            .Respond(HttpStatusCode.OK, Page(Table())).Respond(HttpStatusCode.OK, Metadata);

        var json = (await _dv.RunOkAsync("table", "metadata", "cts_project", "--json")).Json();
        var text = (await _dv.RunOkAsync("table", "metadata", "cts_project")).Output;

        var table = json.GetProperty("table");
        Assert.Equal("Project", table.GetProperty("displayName").GetString());
        var column = Assert.Single(table.GetProperty("columns").EnumerateArray());
        Assert.Equal("String", column.GetProperty("type").GetString());
        Assert.Contains("cts_projectname  String", text, StringComparison.Ordinal);
        Assert.False(table.TryGetProperty("displayNames", out _));
        Assert.False(table.TryGetProperty("pluralNames", out _));
        Assert.False(table.TryGetProperty("descriptions", out _));
        Assert.False(column.TryGetProperty("displayNames", out _));
        Assert.False(column.TryGetProperty("descriptions", out _));
        Assert.Equal(JsonValueKind.Null, column.GetProperty("description").ValueKind);
        Assert.False(column.GetProperty("isRenameable").GetBoolean());
    }

    [Fact]
    public async Task Metadata_writes_labels_in_every_language_and_the_column_flags_as_json()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.OK, AccountCreatedOn);

        var json = (await _dv.RunOkAsync("table", "metadata", "account", "--column", "createdon", "--all-languages", "--json")).Json();

        var table = json.GetProperty("table");
        Assert.Equal("Firma", table.GetProperty("displayName").GetString());
        Assert.Equal("Account", table.GetProperty("displayNames").GetProperty("1033").GetString());
        Assert.Equal("Firmen", table.GetProperty("pluralNames").GetProperty("1031").GetString());
        Assert.Equal(JsonValueKind.Null, table.GetProperty("description").ValueKind);
        Assert.Empty(table.GetProperty("descriptions").EnumerateObject());
        var column = Assert.Single(table.GetProperty("columns").EnumerateArray());
        Assert.Equal("Erstellt am", column.GetProperty("displayName").GetString());
        Assert.Equal(["1031", "1033"], column.GetProperty("displayNames").EnumerateObject().Select(p => p.Name));
        Assert.Equal("Created On", column.GetProperty("displayNames").GetProperty("1033").GetString());
        Assert.Equal("Datum der Erstellung.", column.GetProperty("description").GetString());
        Assert.Equal("Date the record was created.", column.GetProperty("descriptions").GetProperty("1033").GetString());
        Assert.True(column.GetProperty("isManaged").GetBoolean());
        Assert.True(column.GetProperty("isCustomizable").GetBoolean());
        Assert.False(column.GetProperty("isRenameable").GetBoolean());
        Assert.Contains("$filter=LogicalName eq 'createdon'", Uri.UnescapeDataString(_dv.Http.Requests[1].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_with_a_column_writes_its_label_description_and_flags_in_the_users_language()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.OK, AccountCreatedOn);

        var text = (await _dv.RunOkAsync("table", "metadata", "account", "--column", "createdon")).Output;

        Assert.Contains("Display name: Erstellt am" + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Contains("Description:  Datum der Erstellung." + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Contains("Renameable:   no", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Created On", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_with_a_column_and_all_languages_writes_every_label_and_description()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.OK, AccountCreatedOn);

        var text = (await _dv.RunOkAsync("table", "metadata", "account", "--column", "createdon", "--all-languages")).Output;

        Assert.Contains("Column:       createdon", text, StringComparison.Ordinal);
        Assert.Contains("Display name: 1031  Erstellt am" + Environment.NewLine + "              1033  Created On", text, StringComparison.Ordinal);
        Assert.Contains("Description:  1031  Datum der Erstellung.", text, StringComparison.Ordinal);
        Assert.Contains("Customizable: yes", text, StringComparison.Ordinal);
        Assert.Contains("Renameable:   no", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DISPLAY NAME", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Metadata_fails_for_an_unknown_column()
    {
        await CreateProfileWithSolutionAsync(_dv);
        _dv.Http.Respond(HttpStatusCode.OK, Page(Table("account", custom: false))).Respond(HttpStatusCode.OK, AccountCreatedOn);

        var result = await _dv.RunAsync("table", "metadata", "account", "--column", "createdon", "--column", "missing", "--json");

        Assert.Equal(1, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("dataverse", error.GetProperty("kind").GetString());
        Assert.Contains("has no column 'missing'", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    private const string AccountCreatedOn = """
        { "LogicalName": "account", "SchemaName": "Account", "EntitySetName": "accounts", "MetadataId": "33333333-3333-3333-3333-333333333333",
          "PrimaryIdAttribute": "accountid", "PrimaryNameAttribute": "name", "IsCustomEntity": false, "OwnershipType": "UserOwned",
          "DisplayName": { "LocalizedLabels": [ { "Label": "Firma", "LanguageCode": 1031 }, { "Label": "Account", "LanguageCode": 1033 } ],
                           "UserLocalizedLabel": { "Label": "Firma", "LanguageCode": 1031 } },
          "DisplayCollectionName": { "LocalizedLabels": [ { "Label": "Firmen", "LanguageCode": 1031 }, { "Label": "Accounts", "LanguageCode": 1033 } ],
                                     "UserLocalizedLabel": { "Label": "Firmen", "LanguageCode": 1031 } },
          "Description": { "LocalizedLabels": [], "UserLocalizedLabel": null },
          "Attributes": [ { "LogicalName": "createdon", "SchemaName": "CreatedOn", "AttributeTypeName": { "Value": "DateTimeType" },
                            "DisplayName": { "LocalizedLabels": [ { "Label": "Created On", "LanguageCode": 1033 }, { "Label": "Erstellt am", "LanguageCode": 1031 } ],
                                             "UserLocalizedLabel": { "Label": "Erstellt am", "LanguageCode": 1031 } },
                            "Description": { "LocalizedLabels": [ { "Label": "Datum der Erstellung.", "LanguageCode": 1031 },
                                                                  { "Label": "Date the record was created.", "LanguageCode": 1033 } ],
                                             "UserLocalizedLabel": { "Label": "Datum der Erstellung.", "LanguageCode": 1031 } },
                            "RequiredLevel": { "Value": "None" }, "IsCustomAttribute": false, "IsValidForCreate": false, "IsValidForUpdate": false,
                            "IsManaged": true, "IsCustomizable": { "Value": true }, "IsRenameable": { "Value": false } } ] }
        """;
}
