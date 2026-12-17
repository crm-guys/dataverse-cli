using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Customizations;

/// <summary>
/// Finds unpublished drafts of forms, views, charts and web resources. Dataverse has no column
/// that marks a draft, so the version read through <c>RetrieveUnpublished</c> is compared with
/// the published one, column by column. Form labels are compared only in the language the
/// published read returns them in, normally the reader's. Drafts of columns, table properties,
/// the ribbon and choices are not covered.
/// </summary>
public sealed class DraftService
{
    private const string RetrieveUnpublished = "Microsoft.Dynamics.CRM.RetrieveUnpublished()";
    private const string RetrieveUnpublishedMultiple = "Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()";

    private static readonly DraftTable[] Tables =
    [
        new(DraftKind.Form, "systemform", "systemforms", "formid", "objecttypecode", ["formxml"]),
        new(DraftKind.View, "savedquery", "savedqueries", "savedqueryid", "returnedtypecode", ["fetchxml", "layoutxml"]),
        new(DraftKind.Chart, "savedqueryvisualization", "savedqueryvisualizations", "savedqueryvisualizationid", "primaryentitytypecode", ["datadescription", "presentationdescription"]),
        new(DraftKind.WebResource, "webresource", "webresourceset", "webresourceid", null, ["content"]),
    ];

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public DraftService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Gets the kinds of component whose drafts the service finds.</summary>
    public static IReadOnlyList<DraftKind> Kinds { get; } = [.. Tables.Select(t => t.Kind)];

    /// <summary>Gets the logical names of the tables whose records have unpublished versions.</summary>
    public static IReadOnlyList<string> TableNames { get; } = [.. Tables.Select(t => t.LogicalName)];

    /// <summary>Tells whether the records of a table have unpublished versions.</summary>
    /// <param name="table">The logical name of the table, such as <c>systemform</c>.</param>
    /// <returns><see langword="true"/> for forms, views, charts and web resources.</returns>
    public static bool HasDrafts(string table) => Find(table) is not null;

    /// <summary>Lists the drafts of the forms, views and charts of a table: everything publishing the table would take live.</summary>
    /// <param name="table">The logical name of the table, such as <c>account</c>.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The drafts, forms first, then views, then charts, each ordered by name.</returns>
    /// <exception cref="DataverseException">A request failed.</exception>
    public async Task<IReadOnlyList<Draft>> ListAsync(string table, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var drafts = new List<Draft>();
        foreach (var type in Tables.Where(t => t.ParentColumn is not null))
        {
            var query = $"?$select={type.Columns}&$filter={type.ParentColumn} eq {ODataLiteral.String(table.ToLowerInvariant())}";
            var published = await _client.GetCollectionAsync<JsonElement>(type.EntitySetName + query, cancellationToken).ConfigureAwait(false);
            var unpublished = await _client.GetCollectionAsync<JsonElement>($"{type.EntitySetName}/{RetrieveUnpublishedMultiple}{query}", cancellationToken)
                .ConfigureAwait(false);
            var publishedById = published.ToDictionary(r => type.Id(r));

            // creating and deleting publish at once, so both reads hold the same records
            drafts.AddRange(unpublished
                .Select(draft => type.Compare(publishedById.TryGetValue(type.Id(draft), out var record) ? record : null, draft))
                .OfType<Draft>()
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase));
        }

        return drafts;
    }

    /// <summary>Reads the draft of one form, view, chart or web resource.</summary>
    /// <param name="table">The logical name of the record's table: <c>systemform</c>, <c>savedquery</c>, <c>savedqueryvisualization</c> or <c>webresource</c>.</param>
    /// <param name="id">The ID of the record.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The draft, or <see langword="null"/> when the unpublished version equals the published one.</returns>
    /// <exception cref="ArgumentException">The records of <paramref name="table"/> have no unpublished versions.</exception>
    /// <exception cref="DataverseException">The record does not exist, or a request failed.</exception>
    public async Task<Draft?> GetAsync(string table, Guid id, CancellationToken cancellationToken)
    {
        var type = Find(table) ?? throw new ArgumentException($"The records of table '{table}' have no unpublished versions.", nameof(table));
        var record = $"{type.EntitySetName}({id})";
        var select = $"?$select={type.Columns}";
        var published = await _client.GetAsync<JsonElement>(record + select, cancellationToken).ConfigureAwait(false);
        var unpublished = await _client.GetAsync<JsonElement>($"{record}/{RetrieveUnpublished}{select}", cancellationToken).ConfigureAwait(false);
        return type.Compare(published, unpublished);
    }

    private static DraftTable? Find(string table) =>
        Tables.FirstOrDefault(t => string.Equals(t.LogicalName, table, StringComparison.OrdinalIgnoreCase));

    private sealed record DraftTable(
        DraftKind Kind,
        string LogicalName,
        string EntitySetName,
        string IdColumn,
        string? ParentColumn,
        IReadOnlyList<string> ContentColumns)
    {
        internal string Columns => string.Join(',', new[] { IdColumn, "name", ParentColumn }.OfType<string>().Concat(ContentColumns));

        internal Guid Id(JsonElement record) => record.GetProperty(IdColumn).GetGuid();

        internal Draft? Compare(JsonElement? published, JsonElement unpublished)
        {
            var changed = ContentColumns.Where(c => !SameValue(c, Value(published, c), Value(unpublished, c))).ToList();
            return changed.Count == 0
                ? null
                : new Draft(Kind, Id(unpublished), Value(unpublished, "name")?.GetString(), ParentColumn is null ? null : Value(unpublished, ParentColumn)?.GetString(), changed);
        }

        private static JsonElement? Value(JsonElement? record, string column) =>
            record is { } r && r.TryGetProperty(column, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

        private static bool SameValue(string column, JsonElement? published, JsonElement? unpublished)
        {
            if (published is null || unpublished is null)
            {
                return published is null && unpublished is null;
            }

            return column == "formxml" && published.Value.ValueKind == JsonValueKind.String && unpublished.Value.ValueKind == JsonValueKind.String
                ? SameFormXml(published.Value.GetString()!, unpublished.Value.GetString()!)
                : JsonElement.DeepEquals(published.Value, unpublished.Value);
        }
    }

    /// <summary>
    /// Compares the published and unpublished <c>formxml</c> of a form. The published read holds
    /// each label in one language only, the reader's or a fallback, while the unpublished read
    /// holds every language. Both are reduced to the languages the published one shows, keeping
    /// per label the language the published form uses most.
    /// </summary>
    /// <param name="published">The published <c>formxml</c>.</param>
    /// <param name="unpublished">The unpublished <c>formxml</c>.</param>
    /// <returns>Whether the forms are the same apart from the languages the published read leaves out.</returns>
    internal static bool SameFormXml(string published, string unpublished)
    {
        XElement publishedForm;
        XElement unpublishedForm;
        try
        {
            publishedForm = XElement.Parse(published);
            unpublishedForm = XElement.Parse(unpublished);
        }
        catch (XmlException)
        {
            return published == unpublished;
        }

        var languages = Labels(publishedForm)
            .Select(LanguageCode)
            .GroupBy(code => code)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key)
            .ToList();
        KeepOneLanguage(publishedForm, languages);
        KeepOneLanguage(unpublishedForm, languages);
        return XNode.DeepEquals(publishedForm, unpublishedForm);
    }

    private static IEnumerable<XElement> Labels(XElement form) =>
        form.Descendants().Where(e => e.Name.LocalName == "labels").SelectMany(labels => labels.Elements().Where(e => e.Name.LocalName == "label"));

    private static string LanguageCode(XElement label) => (string?)label.Attribute("languagecode") ?? string.Empty;

    private static void KeepOneLanguage(XElement form, List<string> languages)
    {
        foreach (var labels in form.Descendants().Where(e => e.Name.LocalName == "labels").ToList())
        {
            var all = labels.Elements().Where(e => e.Name.LocalName == "label").ToList();
            var kept = all.Where(l => languages.Contains(LanguageCode(l))).MinBy(l => languages.IndexOf(LanguageCode(l)));
            foreach (var label in all.Where(l => l != kept))
            {
                label.Remove();
            }
        }
    }
}

/// <summary>A kind of component whose drafts <see cref="DraftService"/> finds.</summary>
public enum DraftKind
{
    /// <summary>A form (<c>systemform</c>).</summary>
    Form,

    /// <summary>A system view (<c>savedquery</c>).</summary>
    View,

    /// <summary>A system chart (<c>savedqueryvisualization</c>).</summary>
    Chart,

    /// <summary>A web resource (<c>webresource</c>).</summary>
    WebResource,
}

/// <summary>A component whose unpublished version differs from its published one.</summary>
/// <param name="Kind">The kind of component.</param>
/// <param name="Id">The ID of the record.</param>
/// <param name="Name">The name in the unpublished version, if any.</param>
/// <param name="Table">The logical name of the table a form, view or chart belongs to; <see langword="null"/> for a web resource.</param>
/// <param name="Changed">The columns whose unpublished value differs, such as <c>formxml</c>.</param>
public sealed record Draft(DraftKind Kind, Guid Id, string? Name, string? Table, IReadOnlyList<string> Changed);
