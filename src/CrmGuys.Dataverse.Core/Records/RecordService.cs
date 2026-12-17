using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Records;

/// <summary>Queries, creates and updates records.</summary>
public sealed class RecordService
{
    /// <summary>The largest page Dataverse returns.</summary>
    internal const int MaxPageSize = 5000;

    private const string FormattedValueAnnotation = "OData.Community.Display.V1.FormattedValue";
    private const string PagingCookieAnnotation = "@Microsoft.Dynamics.CRM.fetchxmlpagingcookie";
    private const string MoreRecordsAnnotation = "@Microsoft.Dynamics.CRM.morerecords";

    private readonly DataverseClient _client;
    private readonly TableService _tables;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public RecordService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _tables = new TableService(client);
    }

    /// <summary>Queries the records of a table with OData, reading every page up to <see cref="RecordQuery.Top"/> records.</summary>
    /// <param name="query">The query.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The records.</returns>
    /// <exception cref="InputException">
    /// <see cref="RecordQuery.Top"/> is not positive, or <see cref="RecordQuery.Unpublished"/> is set for a table whose records have no unpublished versions.
    /// </exception>
    /// <exception cref="DataverseException">The table does not exist, or a request failed, for example because the filter is invalid.</exception>
    public async Task<RecordSet> QueryAsync(RecordQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Top is <= 0)
        {
            throw new InputException($"The number of records to return must be positive, not {query.Top}.");
        }

        if (query.Unpublished && !DraftService.HasDrafts(query.Table))
        {
            throw new InputException(
                $"Table '{query.Table}' has no unpublished versions; only {string.Join(", ", DraftService.TableNames)} have.");
        }

        var table = await _tables.GetAsync(query.Table, cancellationToken).ConfigureAwait(false);
        var source = query.Unpublished ? $"{table.EntitySetName}/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()" : table.EntitySetName;
        var options = new List<string>();
        if (query.Select.Count > 0)
        {
            options.Add("$select=" + Uri.EscapeDataString(string.Join(',', query.Select)));
        }

        Add(options, "$filter", query.Filter);
        Add(options, "$orderby", query.OrderBy);
        Add(options, "$expand", query.Expand);
        var path = options.Count == 0 ? source : $"{source}?{string.Join('&', options)}";
        var pageSize = Math.Min(query.Top ?? MaxPageSize, MaxPageSize);
        var prefer = string.Create(CultureInfo.InvariantCulture, $"odata.maxpagesize={pageSize}");
        if (query.FormattedValues)
        {
            prefer += $",odata.include-annotations=\"{FormattedValueAnnotation}\"";
        }

        var records = await _client.GetCollectionAsync<JsonElement>(path, new Dictionary<string, string> { ["Prefer"] = prefer }, query.Top, cancellationToken)
            .ConfigureAwait(false);
        return new RecordSet(table.LogicalName, records);
    }

    /// <summary>
    /// Queries records with FetchXML. Without <c>top</c> or <c>page</c> in the query, every page is
    /// read with the paging cookie, <c>count</c> records per page (5000 by default).
    /// </summary>
    /// <param name="fetchXml">The FetchXML query.</param>
    /// <param name="formattedValues">Whether records carry formatted values as annotations.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The records.</returns>
    /// <exception cref="InputException">The query is not FetchXML with an entity.</exception>
    /// <exception cref="DataverseException">The table does not exist, or a request failed, for example because the query is invalid.</exception>
    public async Task<RecordSet> QueryFetchXmlAsync(string fetchXml, bool formattedValues, CancellationToken cancellationToken)
    {
        var fetch = ParseFetch(fetchXml);
        var entityName = fetch.Element("entity")?.Attribute("name")?.Value;
        if (string.IsNullOrWhiteSpace(entityName))
        {
            throw new InputException("The FetchXML query has no <entity name=\"...\"> element.");
        }

        var table = await _tables.GetAsync(entityName, cancellationToken).ConfigureAwait(false);
        var annotations = $"{PagingCookieAnnotation[1..]},{MoreRecordsAnnotation[1..]}";
        if (formattedValues)
        {
            annotations += "," + FormattedValueAnnotation;
        }

        var headers = new Dictionary<string, string> { ["Prefer"] = $"odata.include-annotations=\"{annotations}\"" };
        var paged = fetch.Attribute("top") is null && fetch.Attribute("page") is null;
        if (paged && fetch.Attribute("count") is null)
        {
            fetch.SetAttributeValue("count", MaxPageSize);
        }

        var records = new List<JsonElement>();
        for (var page = 1; ; page++)
        {
            if (paged)
            {
                fetch.SetAttributeValue("page", page);
            }

            var path = $"{table.EntitySetName}?fetchXml={Uri.EscapeDataString(fetch.ToString(SaveOptions.DisableFormatting))}";
            var result = await _client.GetAsync<JsonElement>(path, headers, cancellationToken).ConfigureAwait(false);
            records.AddRange(result.GetProperty("value").EnumerateArray().Select(r => r.Clone()));
            var more = result.TryGetProperty(MoreRecordsAnnotation, out var flag) && flag.ValueKind == JsonValueKind.True;
            if (!paged || !more)
            {
                break;
            }

            fetch.SetAttributeValue("paging-cookie", PagingCookie(result));
        }

        return new RecordSet(table.LogicalName, records);
    }

    /// <summary>Creates a record.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="values">The column values as a JSON object, as the Web API takes them.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The ID of the created record.</returns>
    /// <exception cref="InputException"><paramref name="values"/> is not a JSON object.</exception>
    /// <exception cref="DataverseException">The table does not exist, or the request failed.</exception>
    public async Task<Guid> CreateAsync(string table, JsonElement values, CancellationToken cancellationToken)
    {
        RequireObject(values);
        var target = await _tables.GetAsync(table, cancellationToken).ConfigureAwait(false);
        return await _client.CreateForIdAsync(target.EntitySetName, values, null, longRunning: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Changes columns of an existing record; never creates one. Changing a form, view, chart or
    /// web resource replaces its unpublished draft, so unless <paramref name="overwriteDraft"/> is
    /// set, such a record is changed only when it has no draft that differs from the published version.
    /// </summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="id">The ID of the record.</param>
    /// <param name="values">The changed column values as a JSON object, as the Web API takes them.</param>
    /// <param name="overwriteDraft">Whether to replace the draft of a form, view, chart or web resource without checking for one.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>A task that completes when the record is changed.</returns>
    /// <exception cref="InputException"><paramref name="values"/> is not a JSON object.</exception>
    /// <exception cref="UnpublishedChangesException">The record has a draft, and <paramref name="overwriteDraft"/> is not set.</exception>
    /// <exception cref="DataverseException">The table or record does not exist, or the request failed.</exception>
    public async Task UpdateAsync(string table, Guid id, JsonElement values, bool overwriteDraft, CancellationToken cancellationToken)
    {
        RequireObject(values);
        var target = await _tables.GetAsync(table, cancellationToken).ConfigureAwait(false);
        if (!overwriteDraft
            && DraftService.HasDrafts(target.LogicalName)
            && await new DraftService(_client).GetAsync(target.LogicalName, id, cancellationToken).ConfigureAwait(false) is { } draft)
        {
            throw new UnpublishedChangesException(target.LogicalName, draft);
        }

        await _client.UpdateAsync($"{target.EntitySetName}({id})", values, cancellationToken).ConfigureAwait(false);
    }

    private static void Add(List<string> options, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            options.Add($"{name}={Uri.EscapeDataString(value)}");
        }
    }

    private static void RequireObject(JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Object)
        {
            throw new InputException("The record values must be a JSON object, such as {\"name\": \"Contoso\"}.");
        }
    }

    private static XElement ParseFetch(string fetchXml)
    {
        XElement fetch;
        try
        {
            fetch = XElement.Parse(fetchXml);
        }
        catch (XmlException ex)
        {
            throw new InputException($"The FetchXML query is not valid XML: {ex.Message}", ex);
        }

        return fetch.Name.LocalName == "fetch" ? fetch : throw new InputException("A FetchXML query starts with <fetch>.");
    }

    // the annotation is a <cookie> element whose pagingcookie attribute holds the cookie, url-encoded twice
    private static string? PagingCookie(JsonElement result)
    {
        if (!result.TryGetProperty(PagingCookieAnnotation, out var annotation) || annotation.GetString() is not { Length: > 0 } cookie)
        {
            return null;
        }

        var encoded = XElement.Parse(cookie).Attribute("pagingcookie")?.Value;
        return encoded is null ? null : Uri.UnescapeDataString(Uri.UnescapeDataString(encoded));
    }
}
