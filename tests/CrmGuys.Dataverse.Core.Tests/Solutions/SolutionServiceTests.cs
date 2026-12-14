using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Solutions;

public sealed class SolutionServiceTests : IDisposable
{
    private const string SolutionId = "22222222-2222-2222-2222-222222222222";

    private const string CoreJson =
        $$"""
        {
          "solutionid": "{{SolutionId}}", "uniquename": "contoso_core", "friendlyname": "Contoso Core",
          "version": "1.2.3.4", "ismanaged": false, "description": "Core",
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345, "description": null }
        }
        """;

    private static readonly Publisher Contoso = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), "contoso", "Contoso", "cts", 12345, null);

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, "$filter=isvisible eq true and ismanaged eq false")]
    [InlineData(true, "$filter=isvisible eq true&")]
    public async Task List_reads_visible_solutions_with_their_publisher(bool includeManaged, string expectedFilter)
    {
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{CoreJson}} ] }""");

        var solutions = await new SolutionService(_api.CreateClient()).ListAsync(includeManaged, Ct);

        var solution = Assert.Single(solutions);
        Assert.Equal(new Solution(Guid.Parse(SolutionId), "contoso_core", "Contoso Core", "1.2.3.4", false, "Core", Contoso), solution);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.Query);
        Assert.Contains(expectedFilter, query, StringComparison.Ordinal);
        Assert.Contains("$expand=publisherid($select=publisherid,uniquename,", query, StringComparison.Ordinal);
        Assert.Contains("$orderby=uniquename", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_fails_for_an_unknown_solution()
    {
        _api.Handler.Respond(HttpStatusCode.OK, """{ "value": [] }""");

        var ex = await Assert.ThrowsAsync<DataverseException>(() => new SolutionService(_api.CreateClient()).GetAsync("missing", Ct));

        Assert.Contains("'missing' does not exist", ex.Message, StringComparison.Ordinal);
        Assert.Contains("$filter=uniquename eq 'missing'", Uri.UnescapeDataString(_api.Handler.Requests[0].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_binds_the_publisher_and_defaults_the_version()
    {
        _api.Handler.Respond(HttpStatusCode.Created, CoreJson.Replace("1.2.3.4", "1.0.0.0", StringComparison.Ordinal));

        var created = await new SolutionService(_api.CreateClient()).CreateAsync(new NewSolution("contoso_core", "Contoso Core", Contoso), Ct);

        Assert.Equal(Contoso, created.Publisher);
        Assert.Equal("1.0.0.0", created.Version);
        using var body = JsonDocument.Parse(_api.Handler.Requests[0].Body!);
        Assert.Equal("contoso_core", body.RootElement.GetProperty("uniquename").GetString());
        Assert.Equal("Contoso Core", body.RootElement.GetProperty("friendlyname").GetString());
        Assert.Equal("1.0.0.0", body.RootElement.GetProperty("version").GetString());
        Assert.Equal($"/publishers({Contoso.Id})", body.RootElement.GetProperty("publisherid@odata.bind").GetString());
    }

    [Theory]
    [InlineData("core-solution", "Core")]
    [InlineData("_core", "Core")]
    [InlineData("core", "")]
    public async Task Create_rejects_invalid_names_without_sending_anything(string uniqueName, string displayName)
    {
        var service = new SolutionService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(new NewSolution(uniqueName, displayName, Contoso), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Create_rejects_unique_names_longer_than_65_characters()
    {
        var service = new SolutionService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.CreateAsync(new NewSolution(new string('a', 66), "Core", Contoso), Ct));
    }

    [Fact]
    public async Task SetVersion_patches_the_solution_found_by_unique_name()
    {
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{CoreJson}} ] }""").Respond(HttpStatusCode.NoContent);

        var change = await new SolutionService(_api.CreateClient()).SetVersionAsync("contoso_core", new SolutionVersion(2, 0, 0, 0), Ct);

        Assert.Equal(new SolutionVersionChange("contoso_core", "1.2.3.4", new SolutionVersion(2, 0, 0, 0)), change);
        var patch = _api.Handler.Requests[1];
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal($"/api/data/v9.2/solutions({SolutionId})", patch.Uri.AbsolutePath);
        Assert.Equal("""{"version":"2.0.0.0"}""", patch.Body);
        Assert.Equal("*", patch.Header("If-Match"));
    }

    [Theory]
    [InlineData(SolutionVersionPart.Major, "2.0.0.0")]
    [InlineData(SolutionVersionPart.Minor, "1.3.0.0")]
    [InlineData(SolutionVersionPart.Build, "1.2.4.0")]
    [InlineData(SolutionVersionPart.Revision, "1.2.3.5")]
    public async Task IncrementVersion_increments_the_current_version(SolutionVersionPart part, string expected)
    {
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{CoreJson}} ] }""").Respond(HttpStatusCode.NoContent);

        var change = await new SolutionService(_api.CreateClient()).IncrementVersionAsync("contoso_core", part, Ct);

        Assert.Equal(expected, change.Version.ToString());
        Assert.Equal($$"""{"version":"{{expected}}"}""", _api.Handler.Requests[1].Body);
    }

    [Fact]
    public async Task IncrementVersion_fails_on_a_version_it_cannot_read()
    {
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "value": [ {{CoreJson.Replace("1.2.3.4", "1.x", StringComparison.Ordinal)}} ] }""");

        await Assert.ThrowsAsync<DataverseException>(() =>
            new SolutionService(_api.CreateClient()).IncrementVersionAsync("contoso_core", SolutionVersionPart.Build, Ct));
        Assert.Single(_api.Handler.Requests);
    }
}
