using System.Net;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Schema;

public sealed class SchemaContextTests : IDisposable
{
    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string SolutionPage(bool managed) =>
        $$"""
        { "value": [ {
          "solutionid": "22222222-2222-2222-2222-222222222222", "uniquename": "contoso_core", "friendlyname": "Contoso Core",
          "version": "1.0.0.0", "ismanaged": {{(managed ? "true" : "false")}},
          "publisherid": { "publisherid": "11111111-1111-1111-1111-111111111111", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 } } ] }
        """;

    [Fact]
    public async Task Load_reads_the_solution_publisher_and_languages()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, SolutionPage(managed: false))
            .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1033 } ] }""")
            .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1033, 1031 ] }""");

        var context = await SchemaContext.LoadAsync(_api.CreateClient(), "contoso_core", 1031, Ct);

        Assert.Equal("cts", context.Prefix);
        Assert.Equal(123_450_000, context.FirstOptionValue);
        Assert.Equal(1031, context.Languages.DefaultLanguage);
        Assert.Equal("contoso_core", context.SolutionHeader()["MSCRM.SolutionUniqueName"]);
    }

    [Fact]
    public async Task A_managed_solution_is_refused()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, SolutionPage(managed: true))
            .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1033 } ] }""")
            .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1033 ] }""");

        var ex = await Assert.ThrowsAsync<InputException>(() => SchemaContext.LoadAsync(_api.CreateClient(), "contoso_core", null, Ct));

        Assert.Contains("managed", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_label_resolves_against_the_languages()
    {
        var context = new SchemaContext(SchemaFixtures.Solution, new LabelLanguages(1033, [1033], null));

        Assert.Throws<InputException>(() => context.Label(LabelText.Parse("Project|1031=Projekt"), "display name"));
    }
}
