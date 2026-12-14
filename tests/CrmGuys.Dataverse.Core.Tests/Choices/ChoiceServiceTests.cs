using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Choices;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Choices;

public sealed class ChoiceServiceTests : IDisposable
{
    private const string ChoiceId = "55555555-5555-5555-5555-555555555555";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static string ChoiceJson(string type = "Picklist") =>
        $$"""
        { "Name": "cts_priority", "MetadataId": "{{ChoiceId}}", "OptionSetType": "{{type}}",
          "Options": [ { "Value": 123450000, "Label": { "UserLocalizedLabel": { "Label": "Low", "LanguageCode": 1033 } } },
                       { "Value": 123450001, "Label": { "UserLocalizedLabel": null } } ] }
        """;

    private static NewChoice Priority() =>
        new("cts_priority", LabelText.Parse("Priority|1031=Priorität"), [LabelText.Parse("Low|1031=Niedrig"), LabelText.Parse("High|1031=Hoch")]);

    [Fact]
    public async Task Create_posts_a_global_choice_numbered_from_the_option_value_prefix()
    {
        _api.Handler
            .Respond(HttpStatusCode.NotFound, """{ "error": { "code": "0x80040217", "message": "Could not find optionset" } }""")
            .Respond(HttpStatusCode.NoContent, configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/GlobalOptionSetDefinitions({ChoiceId})"))
            .Respond(HttpStatusCode.OK, ChoiceJson());

        var change = await new ChoiceService(_api.CreateClient()).CreateAsync(Priority(), SchemaFixtures.Context(), Ct);

        Assert.True(change.Created);
        Assert.Equal([new ChoiceOption(123450000, "Low"), new ChoiceOption(123450001, null)], change.Component.Options);
        Assert.EndsWith("GlobalOptionSetDefinitions(Name='cts_priority')", Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.AbsoluteUri), StringComparison.Ordinal);
        var post = _api.Handler.Requests[1];
        Assert.Equal("contoso_core", post.Header("MSCRM.SolutionUniqueName"));
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal("cts_priority", body.GetProperty("Name").GetString());
        Assert.True(body.GetProperty("IsGlobal").GetBoolean());
        Assert.Equal("Picklist", body.GetProperty("OptionSetType").GetString());
        var options = body.GetProperty("Options").EnumerateArray().ToList();
        Assert.Equal([123450000, 123450001], options.Select(o => o.GetProperty("Value").GetInt32()));
        Assert.Equal(2, options[1].GetProperty("Label").GetProperty("LocalizedLabels").GetArrayLength());
    }

    [Fact]
    public async Task Create_leaves_an_existing_choice_unchanged()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, ChoiceJson())
            .Respond(HttpStatusCode.OK, """{ "value": [ { "solutioncomponentid": "44444444-4444-4444-4444-444444444444" } ] }""");

        var change = await new ChoiceService(_api.CreateClient()).CreateAsync(Priority(), SchemaFixtures.Context(), Ct);

        Assert.False(change.Created);
        Assert.False(change.AddedToSolution);
        Assert.Contains("componenttype eq 9", Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_fails_when_the_name_is_a_global_option_set_of_another_type()
    {
        _api.Handler.Respond(HttpStatusCode.OK, ChoiceJson("Boolean"));

        await Assert.ThrowsAsync<SchemaConflictException>(() => new ChoiceService(_api.CreateClient()).CreateAsync(Priority(), SchemaFixtures.Context(), Ct));
    }

    [Fact]
    public async Task Create_refuses_a_choice_without_options()
    {
        var service = new ChoiceService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(Priority() with { Options = [] }, SchemaFixtures.Context(), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Find_returns_null_for_a_missing_choice_and_other_errors_propagate()
    {
        _api.Handler
            .Respond(HttpStatusCode.NotFound, """{ "error": { "code": "0x80040217", "message": "Could not find optionset" } }""")
            .Respond(HttpStatusCode.Forbidden, """{ "error": { "code": "0x80040220", "message": "No privilege" } }""");
        var service = new ChoiceService(_api.CreateClient());

        Assert.Null(await service.FindAsync("cts_priority", Ct));
        await Assert.ThrowsAsync<DataverseException>(() => service.FindAsync("cts_priority", Ct));
    }
}
