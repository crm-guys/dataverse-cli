using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Columns;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Columns;

public sealed class ColumnLabelUpdateTests : IDisposable
{
    private const string TableId = "33333333-3333-3333-3333-333333333333";
    private const string ColumnId = "66666666-6666-6666-6666-666666666666";
    private const string Added = """{ "id": "99999999-9999-9999-9999-999999999999" }""";
    private const string InSolution = """{ "value": [ { "solutioncomponentid": "99999999-9999-9999-9999-999999999999" } ] }""";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(params string[] items) => TableServiceTests.Page(items);

    private static string Attribute() =>
        $$"""{ "LogicalName": "createdon", "SchemaName": "CreatedOn", "MetadataId": "{{ColumnId}}", "AttributeTypeName": { "Value": "DateTimeType" } }""";

    private static string Definition(string german, bool logical = false, string? germanDescription = null) =>
        $$"""
        {
          "@odata.context": "https://contoso.crm4.dynamics.com/api/data/v9.2/$metadata#EntityDefinitions('{{TableId}}')/Attributes/$entity",
          "@odata.type": "#Microsoft.Dynamics.CRM.DateTimeAttributeMetadata",
          "LogicalName": "createdon",
          "MetadataId": "{{ColumnId}}",
          "Format": "DateAndTime",
          "IsLogical": {{(logical ? "true" : "false")}},
          "IsRenameable": { "Value": true, "CanBeChanged": false, "ManagedPropertyLogicalName": "isrenameable" },
          "DisplayName": {
            "LocalizedLabels": [
              { "Label": "Created On", "LanguageCode": 1033, "IsManaged": true },
              { "Label": "{{german}}", "LanguageCode": 1031, "IsManaged": true }
            ],
            "UserLocalizedLabel": { "Label": "Created On", "LanguageCode": 1033, "IsManaged": true }
          },
          "Description": {
            "LocalizedLabels": [
              { "Label": "Date and time the record was created.", "LanguageCode": 1033, "IsManaged": true }
              {{(germanDescription is null ? string.Empty : $$""", { "Label": "{{germanDescription}}", "LanguageCode": 1031 }""")}}
            ],
            "UserLocalizedLabel": { "Label": "Date and time the record was created.", "LanguageCode": 1033, "IsManaged": true }
          }
        }
        """;

    private static JsonElement Body(RecordedRequest request) => JsonDocument.Parse(request.Body!).RootElement;

    private static Dictionary<int, string> Labels(JsonElement label) =>
        label.GetProperty("LocalizedLabels").EnumerateArray().ToDictionary(l => l.GetProperty("LanguageCode").GetInt32(), l => l.GetProperty("Label").GetString()!);

    private Task<ColumnLabelChange> UpdateAsync(LabelText? displayName, LabelText? description = null) =>
        new ColumnService(_api.CreateClient()).UpdateLabelsAsync("cts_project", "CreatedOn", displayName, description, SchemaFixtures.Context(1031), Ct);

    private void RespondColumn(string german) =>
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page(Attribute()))
            .Respond(HttpStatusCode.OK, Definition(german));

    [Fact]
    public async Task Changes_the_given_language_and_sends_every_other_text_as_it_was()
    {
        RespondColumn("Created On");
        _api.Handler
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.OK, Definition("Erstellt am"))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Added)
            .Respond(HttpStatusCode.OK, Added);

        var change = await UpdateAsync(LabelText.Of("Erstellt am"));

        Assert.True(change.Changed);
        Assert.True(change.AddedToSolution);
        Assert.True(change.TableAddedToSolution);
        Assert.Equal("cts_project", change.Table);
        Assert.Equal("createdon", change.Column);
        Assert.Equal(new Dictionary<int, string> { [1031] = "Erstellt am" }, change.DisplayName);
        Assert.Null(change.Description);

        var requests = _api.Handler.Requests;
        Assert.Equal($"/api/data/v9.2/EntityDefinitions({TableId})/Attributes({ColumnId})", requests[2].Uri.AbsolutePath);
        var put = requests[3];
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal(requests[2].Uri.AbsolutePath, put.Uri.AbsolutePath);
        Assert.Equal("true", put.Header("MSCRM.MergeLabels"));
        Assert.Null(put.Header("MSCRM.SolutionUniqueName"));

        var body = Body(put);
        Assert.False(body.TryGetProperty("@odata.context", out _));
        Assert.Equal("#Microsoft.Dynamics.CRM.DateTimeAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("DateAndTime", body.GetProperty("Format").GetString());
        Assert.Equal(new Dictionary<int, string> { [1031] = "Erstellt am", [1033] = "Created On" }, Labels(body.GetProperty("DisplayName")));
        Assert.False(body.GetProperty("DisplayName").TryGetProperty("UserLocalizedLabel", out _));
        Assert.True(body.GetProperty("Description").TryGetProperty("UserLocalizedLabel", out _));

        Assert.Equal(HttpMethod.Get, requests[4].Method);
        var shell = Body(requests[7]);
        Assert.Equal(TableId, shell.GetProperty("ComponentId").GetString());
        Assert.Equal(0, shell.GetProperty("IncludedComponentSettingsValues").GetArrayLength());
        var column = Body(requests[8]);
        Assert.Equal(ColumnId, column.GetProperty("ComponentId").GetString());
        Assert.Equal(2, column.GetProperty("ComponentType").GetInt32());
    }

    [Fact]
    public async Task Changes_both_labels_in_one_request()
    {
        RespondColumn("Created On");
        _api.Handler
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.OK, Definition("Erstellt am", germanDescription: "Zeitpunkt der Erstellung"))
            .Respond(HttpStatusCode.OK, InSolution);

        var change = await UpdateAsync(LabelText.Of("Erstellt am"), LabelText.Parse("Zeitpunkt der Erstellung"));

        Assert.True(change.Changed);
        Assert.False(change.AddedToSolution);
        var body = Body(Assert.Single(_api.Handler.Requests, r => r.Method == HttpMethod.Put));
        Assert.Equal(new Dictionary<int, string> { [1031] = "Zeitpunkt der Erstellung", [1033] = "Date and time the record was created." }, Labels(body.GetProperty("Description")));
    }

    [Fact]
    public async Task Labels_that_have_the_texts_already_are_not_sent()
    {
        RespondColumn("Erstellt am");
        _api.Handler.Respond(HttpStatusCode.OK, InSolution);

        var change = await UpdateAsync(LabelText.Of("Erstellt am"));

        Assert.False(change.Changed);
        Assert.False(change.AddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task A_change_that_Dataverse_ignores_fails_and_adds_nothing()
    {
        RespondColumn("Besitzer (Team)");
        _api.Handler
            .Respond(HttpStatusCode.NoContent)
            .Respond(HttpStatusCode.OK, Definition("Besitzer (Team)", logical: true));

        var error = await Assert.ThrowsAsync<LabelsNotAppliedException>(() => UpdateAsync(LabelText.Of("Team")));

        Assert.Equal("cts_project", error.Table);
        Assert.Equal("createdon", error.Column);
        Assert.Equal([1031], error.Labels["displayName"]);
        Assert.True(error.IsLogical);
        Assert.True(error.IsRenameable);
        Assert.Contains("the display name in 1031 did not change", error.Message, StringComparison.Ordinal);
        Assert.Contains("logical column", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Unknown_column_fails_before_any_change()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson())).Respond(HttpStatusCode.OK, Page());

        var error = await Assert.ThrowsAsync<DataverseException>(() => UpdateAsync(LabelText.Of("x")));

        Assert.Contains("Table 'cts_project' has no column 'CreatedOn'", error.Message, StringComparison.Ordinal);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Without_a_label_nothing_is_sent()
    {
        await Assert.ThrowsAsync<InputException>(() => UpdateAsync(null));

        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task A_language_that_is_not_provisioned_is_refused_before_any_request()
    {
        await Assert.ThrowsAsync<InputException>(() => UpdateAsync(LabelText.Parse("Erstellt am|1036=Créé le")));

        Assert.Empty(_api.Handler.Requests);
    }
}
