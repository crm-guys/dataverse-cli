using System.Net;
using System.Text.Json;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>Scripted answers to the reads that look for unpublished drafts.</summary>
public static class DraftResponses
{
    /// <summary>Serializes column values as one record of the Web API.</summary>
    public static string Record(params (string Column, object? Value)[] columns) =>
        JsonSerializer.Serialize(columns.ToDictionary(c => c.Column, c => c.Value));

    public static string Page(params string[] records) => $$"""{ "value": [ {{string.Join(", ", records)}} ] }""";

    /// <summary>Queues the published and unpublished reads of forms, views and charts of tables without any.</summary>
    public static FakeHttpHandler RespondNoTableDrafts(this FakeHttpHandler http, int tables = 1)
    {
        for (var i = 0; i < tables * 6; i++)
        {
            http.Respond(HttpStatusCode.OK, Page());
        }

        return http;
    }

    /// <summary>Queues the published and unpublished reads of a web resource whose versions are the same.</summary>
    public static FakeHttpHandler RespondNoWebResourceDraft(this FakeHttpHandler http, string id, string name = "cts_/main.js")
    {
        var record = Record(("webresourceid", id), ("name", name), ("content", "YQ=="));
        return http.Respond(HttpStatusCode.OK, record).Respond(HttpStatusCode.OK, record);
    }
}
