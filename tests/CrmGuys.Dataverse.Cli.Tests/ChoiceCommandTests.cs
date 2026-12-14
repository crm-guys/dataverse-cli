using System.Net;
using System.Text.Json;
using static CrmGuys.Dataverse.Cli.Tests.SchemaResponses;

namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class ChoiceCommandTests : IDisposable
{
    private const string ChoiceId = "55555555-5555-5555-5555-555555555555";

    private readonly DvHarness _dv = new();

    public ChoiceCommandTests() => CreateProfileWithSolutionAsync(_dv).GetAwaiter().GetResult();

    public void Dispose() => _dv.Dispose();

    [Fact]
    public async Task Create_writes_the_choice_with_its_options()
    {
        _dv.Http.RespondSchemaContext()
            .Respond(HttpStatusCode.NotFound, """{ "error": { "code": "0x80040217", "message": "Could not find optionset" } }""")
            .RespondCreated("GlobalOptionSetDefinitions", ChoiceId)
            .Respond(HttpStatusCode.OK, $$"""
                { "Name": "cts_priority", "MetadataId": "{{ChoiceId}}", "OptionSetType": "Picklist",
                  "Options": [ { "Value": 123450000, "Label": { "UserLocalizedLabel": { "Label": "Low", "LanguageCode": 1033 } } } ] }
                """);

        var json = (await _dv.RunOkAsync(
            "choice", "create", "--schema-name", "cts_priority", "--display-name", "Priority", "--option", "Low|1031=Niedrig", "--json")).Json();

        Assert.True(json.GetProperty("created").GetBoolean());
        var choice = json.GetProperty("choice");
        Assert.Equal("cts_priority", choice.GetProperty("name").GetString());
        Assert.Equal(123450000, choice.GetProperty("options")[0].GetProperty("value").GetInt32());
        Assert.Equal("Low", choice.GetProperty("options")[0].GetProperty("label").GetString());
        var body = JsonDocument.Parse(_dv.Http.Requests[4].Body!).RootElement;
        Assert.Equal(2, body.GetProperty("Options")[0].GetProperty("Label").GetProperty("LocalizedLabels").GetArrayLength());
    }

    [Fact]
    public async Task Create_needs_an_option()
    {
        var result = await _dv.RunAsync("choice", "create", "--schema-name", "cts_priority", "--display-name", "Priority");

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(_dv.Http.Requests);
    }
}
