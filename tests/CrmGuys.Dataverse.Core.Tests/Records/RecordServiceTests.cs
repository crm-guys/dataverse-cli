using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Records;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Records;

public sealed class RecordServiceTests : IDisposable
{
    private const string RecordId = "99999999-9999-9999-9999-999999999999";

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Account => TableServiceTests.Page(TableServiceTests.TableJson("account", custom: false));

    private static string SystemForm => TableServiceTests.Page(TableServiceTests.TableJson("systemform", custom: false));

    [Fact]
    public async Task Query_resolves_the_entity_set_and_sends_the_query_options()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, """{ "value": [ { "name": "Contoso" } ] }""");

        var result = await new RecordService(_api.CreateClient()).QueryAsync(
            new RecordQuery("account") { Select = ["name", "revenue"], Filter = "name eq 'Contoso & Co'", OrderBy = "name desc", Expand = "primarycontactid($select=fullname)" },
            Ct);

        Assert.Equal("account", result.Table);
        Assert.Equal("Contoso", Assert.Single(result.Records).GetProperty("name").GetString());
        var request = _api.Handler.Requests[1];
        Assert.Equal("/api/data/v9.2/accounts", request.Uri.AbsolutePath);
        Assert.Contains("$filter=name%20eq%20%27Contoso%20%26%20Co%27", request.Uri.Query, StringComparison.Ordinal);
        var query = Uri.UnescapeDataString(request.Uri.Query);
        Assert.Contains("$select=name,revenue", query, StringComparison.Ordinal);
        Assert.Contains("$orderby=name desc", query, StringComparison.Ordinal);
        Assert.Contains("$expand=primarycontactid($select=fullname)", query, StringComparison.Ordinal);
        Assert.Equal("odata.maxpagesize=5000", request.Header("Prefer"));
    }

    [Fact]
    public async Task Query_top_limits_page_size_and_records_and_formatted_values_ask_for_annotations()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, """{ "value": [ { "a": 1 }, { "a": 2 } ], "@odata.nextLink": "https://contoso.crm4.dynamics.com/api/data/v9.2/accounts?$skiptoken=x" }""")
            .Respond(HttpStatusCode.OK, """{ "value": [ { "a": 3 }, { "a": 4 } ] }""");

        var result = await new RecordService(_api.CreateClient()).QueryAsync(new RecordQuery("account") { Top = 3, FormattedValues = true }, Ct);

        Assert.Equal([1, 2, 3], result.Records.Select(r => r.GetProperty("a").GetInt32()));
        Assert.Equal("/api/data/v9.2/accounts", _api.Handler.Requests[1].Uri.PathAndQuery);
        Assert.Equal(
            "odata.maxpagesize=3,odata.include-annotations=\"OData.Community.Display.V1.FormattedValue\"",
            _api.Handler.Requests[1].Header("Prefer"));
    }

    [Fact]
    public async Task Query_refuses_a_top_that_is_not_positive()
    {
        await Assert.ThrowsAsync<InputException>(() => new RecordService(_api.CreateClient()).QueryAsync(new RecordQuery("account") { Top = 0 }, Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task FetchXml_reads_every_page_with_the_paging_cookie()
    {
        var cookie = Uri.EscapeDataString(Uri.EscapeDataString("<cookie page=\"1\"><accountid last=\"{A}\" /></cookie>"));
        _api.Handler
            .Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, $$"""
                { "value": [ { "name": "A" } ], "@Microsoft.Dynamics.CRM.morerecords": true,
                  "@Microsoft.Dynamics.CRM.fetchxmlpagingcookie": "<cookie pagenumber=\"2\" pagingcookie=\"{{cookie}}\" istracking=\"False\" />" }
                """)
            .Respond(HttpStatusCode.OK, """{ "value": [ { "name": "B" } ], "@Microsoft.Dynamics.CRM.morerecords": false }""");

        var result = await new RecordService(_api.CreateClient()).QueryFetchXmlAsync(
            """<fetch><entity name="account"><attribute name="name" /></entity></fetch>""", formattedValues: false, Ct);

        Assert.Equal(["A", "B"], result.Records.Select(r => r.GetProperty("name").GetString()));
        var first = Fetch(_api.Handler.Requests[1]);
        Assert.Equal("1", first.Attribute("page")?.Value);
        Assert.Equal("5000", first.Attribute("count")?.Value);
        var second = Fetch(_api.Handler.Requests[2]);
        Assert.Equal("2", second.Attribute("page")?.Value);
        Assert.Equal("<cookie page=\"1\"><accountid last=\"{A}\" /></cookie>", second.Attribute("paging-cookie")?.Value);
        Assert.Contains("Microsoft.Dynamics.CRM.fetchxmlpagingcookie", _api.Handler.Requests[1].Header("Prefer"), StringComparison.Ordinal);
        Assert.Equal("/api/data/v9.2/accounts", _api.Handler.Requests[1].Uri.AbsolutePath);
    }

    [Fact]
    public async Task FetchXml_with_top_is_sent_once_as_written()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.OK, """{ "value": [ { "name": "A" } ], "@Microsoft.Dynamics.CRM.morerecords": true }""");

        var result = await new RecordService(_api.CreateClient()).QueryFetchXmlAsync(
            """<fetch top="1"><entity name="account" /></fetch>""", formattedValues: true, Ct);

        Assert.Single(result.Records);
        Assert.Equal(2, _api.Handler.Requests.Count);
        Assert.Null(Fetch(_api.Handler.Requests[1]).Attribute("page"));
        Assert.Contains("FormattedValue", _api.Handler.Requests[1].Header("Prefer"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not xml")]
    [InlineData("<query />")]
    [InlineData("<fetch><entity /></fetch>")]
    public async Task FetchXml_refuses_invalid_queries(string fetchXml)
    {
        await Assert.ThrowsAsync<InputException>(() => new RecordService(_api.CreateClient()).QueryFetchXmlAsync(fetchXml, false, Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task Create_posts_the_values_to_the_entity_set_and_returns_the_id()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Account)
            .Respond(HttpStatusCode.NoContent, configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/accounts({RecordId})"));

        var id = await new RecordService(_api.CreateClient()).CreateAsync("account", Json("""{ "name": "Contoso" }"""), Ct);

        Assert.Equal(Guid.Parse(RecordId), id);
        Assert.Equal("/api/data/v9.2/accounts", _api.Handler.Requests[1].Uri.AbsolutePath);
        Assert.Equal("""{"name":"Contoso"}""", _api.Handler.Requests[1].Body);
    }

    [Fact]
    public async Task Update_patches_the_record_and_never_creates_one()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Account).Respond(HttpStatusCode.NoContent);

        await new RecordService(_api.CreateClient()).UpdateAsync("account", Guid.Parse(RecordId), Json("""{ "name": "Fabrikam" }"""), overwriteDraft: false, Ct);

        var request = _api.Handler.Requests[1];
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal($"/api/data/v9.2/accounts({RecordId})", request.Uri.AbsolutePath);
        Assert.Equal("*", request.Header("If-Match"));
    }

    [Fact]
    public async Task Update_of_a_form_checks_for_a_draft_first()
    {
        var form = DraftResponses.Record(("formid", RecordId), ("name", "Account"), ("objecttypecode", "account"), ("formxml", "<form />"));
        _api.Handler
            .Respond(HttpStatusCode.OK, SystemForm)
            .Respond(HttpStatusCode.OK, form)
            .Respond(HttpStatusCode.OK, form)
            .Respond(HttpStatusCode.NoContent);

        await new RecordService(_api.CreateClient()).UpdateAsync("systemform", Guid.Parse(RecordId), Json("""{ "formxml": "<form />" }"""), overwriteDraft: false, Ct);

        var requests = _api.Handler.Requests;
        Assert.Equal($"/api/data/v9.2/systemforms({RecordId})", requests[1].Uri.AbsolutePath);
        Assert.Equal($"/api/data/v9.2/systemforms({RecordId})/Microsoft.Dynamics.CRM.RetrieveUnpublished()", requests[2].Uri.AbsolutePath);
        Assert.Equal(HttpMethod.Patch, requests[3].Method);
    }

    [Fact]
    public async Task Update_of_a_form_with_a_draft_changes_nothing()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, SystemForm)
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("formid", RecordId), ("name", "Account"), ("objecttypecode", "account"), ("formxml", "<form />")))
            .Respond(HttpStatusCode.OK, DraftResponses.Record(("formid", RecordId), ("name", "Account"), ("objecttypecode", "account"), ("formxml", "<form><tabs /></form>")));

        var error = await Assert.ThrowsAsync<UnpublishedChangesException>(() =>
            new RecordService(_api.CreateClient()).UpdateAsync("systemform", Guid.Parse(RecordId), Json("""{ "formxml": "<form />" }"""), overwriteDraft: false, Ct));

        Assert.Equal("systemform", error.Table);
        Assert.Equal(["formxml"], error.Draft!.Changed);
        Assert.Equal(
            $"Form 'Account' ({RecordId}) of table 'account' has unpublished changes to formxml, possibly someone else's work. The update would replace them.",
            error.Message);
        Assert.DoesNotContain(_api.Handler.Requests, r => r.Method == HttpMethod.Patch);
    }

    [Fact]
    public async Task Update_that_overwrites_the_draft_reads_no_draft()
    {
        _api.Handler.Respond(HttpStatusCode.OK, SystemForm).Respond(HttpStatusCode.NoContent);

        await new RecordService(_api.CreateClient()).UpdateAsync("systemform", Guid.Parse(RecordId), Json("""{ "formxml": "<form />" }"""), overwriteDraft: true, Ct);

        Assert.Equal(HttpMethod.Patch, _api.Handler.Requests[1].Method);
    }

    [Fact]
    public async Task Query_of_unpublished_versions_calls_RetrieveUnpublishedMultiple()
    {
        _api.Handler.Respond(HttpStatusCode.OK, SystemForm).Respond(HttpStatusCode.OK, """{ "value": [] }""");

        await new RecordService(_api.CreateClient()).QueryAsync(
            new RecordQuery("systemform") { Select = ["formid", "formxml"], Filter = "objecttypecode eq 'account'", Unpublished = true },
            Ct);

        var request = _api.Handler.Requests[1];
        Assert.Equal("/api/data/v9.2/systemforms/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()", request.Uri.AbsolutePath);
        Assert.Contains("$filter=objecttypecode eq 'account'", Uri.UnescapeDataString(request.Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_of_unpublished_versions_of_other_tables_is_an_input_error()
    {
        var error = await Assert.ThrowsAsync<InputException>(() =>
            new RecordService(_api.CreateClient()).QueryAsync(new RecordQuery("account") { Unpublished = true }, Ct));

        Assert.Contains("systemform, savedquery, savedqueryvisualization, webresource", error.Message, StringComparison.Ordinal);
        Assert.Empty(_api.Handler.Requests);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("\"x\"")]
    public async Task Values_must_be_a_json_object(string json)
    {
        await Assert.ThrowsAsync<InputException>(() => new RecordService(_api.CreateClient()).CreateAsync("account", Json(json), Ct));
        Assert.Empty(_api.Handler.Requests);
    }

    [Fact]
    public async Task A_missing_table_fails()
    {
        _api.Handler.Respond(HttpStatusCode.OK, TableServiceTests.Page());

        await Assert.ThrowsAsync<DataverseException>(() => new RecordService(_api.CreateClient()).QueryAsync(new RecordQuery("cts_missing"), Ct));
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static XElement Fetch(RecordedRequest request)
    {
        var query = request.Uri.Query.TrimStart('?');
        var value = query.Split('&').Single(p => p.StartsWith("fetchXml=", StringComparison.Ordinal))["fetchXml=".Length..];
        return XElement.Parse(Uri.UnescapeDataString(value));
    }
}
