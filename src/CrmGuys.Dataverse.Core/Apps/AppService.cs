using System.Text.Json;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Apps;

/// <summary>
/// Finds model-driven apps and adds existing views and forms to them. A change builds on the
/// unpublished version of the app and is saved as a draft. What the app holds already stays as it
/// is, so a second run changes nothing.
/// </summary>
public sealed class AppService
{
    // a dashboard is a form without a table
    private const string NoTable = "none";

    private const int SiteMapComponent = 62;

    private static readonly ComponentSource Views =
        new(AppComponentKind.View, "savedquery", "savedqueries", "savedqueryid", "returnedtypecode", "querytype", "statecode", ActiveState: 0);

    private static readonly ComponentSource Forms =
        new(AppComponentKind.Form, "systemform", "systemforms", "formid", "objecttypecode", "type", "formactivationstate", ActiveState: 1);

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public AppService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Gets the callback that receives messages for people.</summary>
    public Action<string>? Notice { get; init; }

    /// <summary>Gets an app by its unique name, also one that was never published.</summary>
    /// <param name="uniqueName">The unique name, such as <c>cts_sales</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The app.</returns>
    /// <exception cref="DataverseException">No app has that name, or the request failed.</exception>
    public async Task<App> GetAsync(string uniqueName, CancellationToken cancellationToken) =>
        (await LoadAsync(uniqueName, cancellationToken).ConfigureAwait(false)).ToApp();

    /// <summary>Adds views and forms to an app.</summary>
    /// <param name="uniqueName">The unique name of the app.</param>
    /// <param name="views">The IDs of the system views.</param>
    /// <param name="forms">The IDs of the forms.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What was added, and what the app no longer shows because of it.</returns>
    /// <exception cref="InputException">Neither a view nor a form is given.</exception>
    /// <exception cref="DataverseException">The app, a view or a form does not exist, or a request failed.</exception>
    public async Task<AppChange> AddComponentsAsync(
        string uniqueName, IReadOnlyCollection<Guid> views, IReadOnlyCollection<Guid> forms, bool preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(forms);
        if (views.Count + forms.Count == 0)
        {
            throw new InputException("Name at least one view or form to add.");
        }

        var (app, held, _) = await LoadContentsAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        List<Candidate> requested =
        [
            .. await FindAsync(Views, views, cancellationToken).ConfigureAwait(false),
            .. await FindAsync(Forms, forms, cancellationToken).ConfigureAwait(false),
        ];
        var added = requested.Where(c => !held.Contains(c.Component.Id)).ToList();
        var missingTables = await MissingTablesAsync(added, held, cancellationToken).ConfigureAwait(false);
        var hidden = await HiddenAsync(added, held, missingTables, cancellationToken).ConfigureAwait(false);

        if (added.Count > 0 && app.IsManaged)
        {
            Notice?.Invoke($"App '{app.UniqueName}' belongs to a managed solution; the change is an unmanaged layer on top of it.");
        }

        if (added.Count > 0 && !preview)
        {
            await AddAsync(app, [.. added.Select(c => Reference(c.Source.LogicalName, c.Source.IdColumn, c.Component.Id))], cancellationToken).ConfigureAwait(false);
        }

        return new AppChange(
            app,
            [.. added.Select(c => c.Component)],
            [.. requested.Where(c => held.Contains(c.Component.Id)).Select(c => c.Component)],
            hidden,
            missingTables);
    }

    /// <summary>Reads what the unpublished version of an app holds.</summary>
    /// <param name="uniqueName">The unique name of the app.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The app with the IDs of its components.</returns>
    /// <exception cref="DataverseException">No app has that name, or a request failed.</exception>
    internal async Task<AppContents> LoadContentsAsync(string uniqueName, CancellationToken cancellationToken)
    {
        var app = await LoadAsync(uniqueName, cancellationToken).ConfigureAwait(false);

        // the components belong to one version of the app, which appmoduleidunique identifies
        var components = await _client.GetCollectionAsync<ComponentRecord>(
            $"appmodulecomponents?$select=objectid,componenttype&$filter=_appmoduleidunique_value eq {app.VersionId}", cancellationToken).ConfigureAwait(false);
        return new AppContents(
            app.ToApp(), [.. components.Select(c => c.ObjectId)], components.FirstOrDefault(c => c.Type == SiteMapComponent)?.ObjectId);
    }

    /// <summary>Adds components to an app with <c>AddAppComponents</c>.</summary>
    /// <param name="app">The app.</param>
    /// <param name="references">The components; see <see cref="Reference"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the components are added.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    internal Task AddAsync(App app, IReadOnlyList<Dictionary<string, object?>> references, CancellationToken cancellationToken) =>
        _client.InvokeAsync(
            "AddAppComponents", new Dictionary<string, object?> { ["AppId"] = app.Id, ["Components"] = references }, longRunning: true, cancellationToken);

    /// <summary>Refers to a component the way <c>AddAppComponents</c> expects it.</summary>
    /// <param name="logicalName">The table that holds the component, such as <c>savedquery</c>; for a table, its own logical name.</param>
    /// <param name="idColumn">The primary key column of that table.</param>
    /// <param name="id">The ID of the component; for a table, its metadata ID.</param>
    /// <returns>The reference.</returns>
    internal static Dictionary<string, object?> Reference(string logicalName, string idColumn, Guid id) =>
        new() { ["@odata.type"] = $"Microsoft.Dynamics.CRM.{logicalName}", [idColumn] = id };

    private async Task<AppRecord> LoadAsync(string uniqueName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueName);
        var apps = await _client.GetCollectionAsync<AppRecord>(
            "appmodules/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=appmoduleid,appmoduleidunique,uniquename,name,ismanaged",
            cancellationToken).ConfigureAwait(false);
        return apps.FirstOrDefault(a => string.Equals(a.UniqueName, uniqueName, StringComparison.OrdinalIgnoreCase))
            ?? throw new DataverseException(
                $"App '{uniqueName}' does not exist in {_client.Connection.Environment}. "
                + (apps.Count == 0
                    ? "It has no apps at all."
                    : $"Its apps are: {string.Join(", ", apps.Select(a => a.UniqueName).Order(StringComparer.OrdinalIgnoreCase))}."));
    }

    private async Task<IReadOnlyList<Candidate>> FindAsync(ComponentSource source, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var found = await ReadAsync(source, string.Join(" or ", ids.Distinct().Select(id => $"{source.IdColumn} eq {id}")), cancellationToken).ConfigureAwait(false);
        var missing = ids.Except(found.Select(c => c.Component.Id)).ToList();
        return missing.Count == 0
            ? found
            : throw new DataverseException($"{source.Kind} '{string.Join("', '", missing)}' does not exist in {_client.Connection.Environment}.");
    }

    private async Task<IReadOnlyList<string>> MissingTablesAsync(IEnumerable<Candidate> added, HashSet<Guid> held, CancellationToken cancellationToken)
    {
        var missing = new List<string>();
        foreach (var name in added.Select(c => c.Component.Table).OfType<string>().Distinct())
        {
            var table = await new TableService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false);
            if (!held.Contains(table.MetadataId))
            {
                missing.Add(table.LogicalName);
            }
        }

        return missing;
    }

    private async Task<IReadOnlyList<AppComponent>> HiddenAsync(
        List<Candidate> added, HashSet<Guid> held, IReadOnlyList<string> missingTables, CancellationToken cancellationToken)
    {
        var hidden = new List<AppComponent>();
        var addedIds = added.Select(c => c.Component.Id).ToHashSet();
        foreach (var group in added.GroupBy(c => (c.Source, c.Component.Table)))
        {
            var (source, table) = group.Key;
            if (table is not null && missingTables.Contains(table))
            {
                continue;
            }

            var all = await ReadAsync(source, $"{source.TableColumn} eq {ODataLiteral.String(table ?? NoTable)}", cancellationToken).ConfigureAwait(false);
            foreach (var type in group.Select(c => c.Type).Distinct())
            {
                var sameType = all.Where(c => c.Type == type).ToList();
                if (!sameType.Any(c => held.Contains(c.Component.Id)))
                {
                    hidden.AddRange(sameType
                        .Where(c => c.IsActive && !addedIds.Contains(c.Component.Id))
                        .Select(c => c.Component)
                        .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase));
                }
            }
        }

        return hidden;
    }

    private async Task<IReadOnlyList<Candidate>> ReadAsync(ComponentSource source, string filter, CancellationToken cancellationToken)
    {
        var records = await _client.GetCollectionAsync<JsonElement>(
            $"{source.EntitySetName}?$select={source.IdColumn},name,{source.TableColumn},{source.TypeColumn},{source.StateColumn}&$filter={filter}",
            cancellationToken).ConfigureAwait(false);
        return [.. records.Select(source.Read)];
    }

    private sealed record Candidate(ComponentSource Source, AppComponent Component, int Type, bool IsActive);

    private sealed record ComponentSource(
        AppComponentKind Kind,
        string LogicalName,
        string EntitySetName,
        string IdColumn,
        string TableColumn,
        string TypeColumn,
        string StateColumn,
        int ActiveState)
    {
        internal Candidate Read(JsonElement record)
        {
            var table = record.GetProperty(TableColumn).GetString();
            var component = new AppComponent(
                Kind, record.GetProperty(IdColumn).GetGuid(), record.GetProperty("name").GetString() ?? string.Empty, table is NoTable ? null : table);
            return new Candidate(this, component, record.GetProperty(TypeColumn).GetInt32(), record.GetProperty(StateColumn).GetInt32() == ActiveState);
        }
    }

    private sealed class AppRecord
    {
        [JsonPropertyName("appmoduleid")]
        public Guid Id { get; set; }

        [JsonPropertyName("appmoduleidunique")]
        public Guid VersionId { get; set; }

        [JsonPropertyName("uniquename")]
        public string UniqueName { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        internal App ToApp() => new(Id, UniqueName, Name, IsManaged);
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("objectid")]
        public Guid ObjectId { get; set; }

        [JsonPropertyName("componenttype")]
        public int Type { get; set; }
    }
}

/// <summary>What the unpublished version of an app holds.</summary>
/// <param name="App">The app.</param>
/// <param name="Held">The IDs of its components; for a table, the metadata ID.</param>
/// <param name="SiteMapId">The ID of its site map, or <see langword="null"/> when it has none.</param>
internal sealed record AppContents(App App, HashSet<Guid> Held, Guid? SiteMapId);
