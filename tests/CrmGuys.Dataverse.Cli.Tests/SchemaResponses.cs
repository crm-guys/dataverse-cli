using System.Net;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>Scripted Web API answers shared by the schema and record command tests.</summary>
internal static class SchemaResponses
{
    public const string TableId = "33333333-3333-3333-3333-333333333333";
    public const string SolutionId = "22222222-2222-2222-2222-222222222222";
    public const string PublisherId = "11111111-1111-1111-1111-111111111111";

    public static string Page(params string[] items) => $$"""{ "value": [ {{string.Join(", ", items)}} ] }""";

    public static string Solution(string uniqueName = "contoso_core") =>
        $$"""
        { "solutionid": "{{SolutionId}}", "uniquename": "{{uniqueName}}", "friendlyname": "Contoso Core", "version": "1.0.0.0", "ismanaged": false,
          "publisherid": { "publisherid": "{{PublisherId}}", "uniquename": "contoso", "friendlyname": "Contoso",
                           "customizationprefix": "cts", "customizationoptionvalueprefix": 12345 } }
        """;

    public static string Table(string logicalName = "cts_project", bool custom = true, string id = TableId) =>
        $$"""
        { "LogicalName": "{{logicalName}}", "SchemaName": "{{logicalName}}", "EntitySetName": "{{logicalName}}s", "MetadataId": "{{id}}",
          "PrimaryIdAttribute": "{{logicalName}}id", "PrimaryNameAttribute": "{{logicalName}}name", "IsCustomEntity": {{(custom ? "true" : "false")}} }
        """;

    /// <summary>Queues the answers that load the schema context: the solution, the base language 1033 and the provisioned languages 1033 and 1031.</summary>
    public static FakeHttpHandler RespondSchemaContext(this FakeHttpHandler http, string solution = "contoso_core") =>
        http.Respond(HttpStatusCode.OK, Page(Solution(solution)))
            .Respond(HttpStatusCode.OK, """{ "value": [ { "languagecode": 1033 } ] }""")
            .Respond(HttpStatusCode.OK, """{ "RetrieveProvisionedLanguages": [ 1033, 1031 ] }""");

    public static FakeHttpHandler RespondCreated(this FakeHttpHandler http, string collection, string id) =>
        http.Respond(
            HttpStatusCode.NoContent,
            configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/{collection}({id})"));

    /// <summary>Creates the signed-in profile dev with the solution contoso_core.</summary>
    public static async Task CreateProfileWithSolutionAsync(DvHarness dv, int? language = null)
    {
        await dv.RunOkAsync("profile", "create", "dev", "-e", "https://contoso.crm4.dynamics.com");
        await dv.SignInAsync();
        var store = new ProfileStore(dv.Home);
        store.Update(store.Get("dev") with
        {
            Solution = new ProfileSolution("contoso_core", Guid.Parse(SolutionId)),
            Publisher = new ProfilePublisher("contoso", Guid.Parse(PublisherId), "cts"),
            Language = language,
        });
    }
}
