using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>
/// Lists the components of a solution from <c>solutioncomponent</c>, which holds every component
/// but only as type numbers and IDs, with the names read from where each type keeps them.
/// </summary>
public sealed class ComponentListService
{
    private const string RowColumns = "solutioncomponentid,componenttype,objectid,rootcomponentbehavior,rootsolutioncomponentid";
    private const string DefinitionColumns = "solutioncomponenttype,primaryentityname";
    private const string PartColumns = "LogicalName,MetadataId,DisplayName";

    // keeps each URL far below the length Dataverse accepts
    private const int ValuesPerFilter = 50;

    // tables whose primary name column is missing or often empty; the first column with a value names the record
    private static readonly Dictionary<string, RecordName> NameColumns = new(StringComparer.Ordinal)
    {
        ["sitemap"] = new(["sitemapname", "sitemapnameunique"]),
        ["displaystring"] = new(["displaystringkey"]),
        ["appsetting"] = new(["uniquename"], Through: "settingdefinitionid"),
        ["organizationsetting"] = new(["uniquename"]),
        ["connectionreference"] = new(["connectionreferencedisplayname", "connectionreferencelogicalname"]),
        ["botcomponent"] = new(["name", "schemaname"]),
        ["dvtablesearchentity"] = new(["name", "entitylogicalname"]),
    };

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public ComponentListService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>
    /// Lists the components of a solution, each with the components that belong to it, such as the
    /// forms of a table or the settings of an app, nested below. A component whose name dv cannot
    /// read is listed with its type number and ID.
    /// </summary>
    /// <param name="solution">The unique name of the solution, managed or unmanaged.</param>
    /// <param name="type">
    /// Only components of this type, by name (such as <c>form</c> or <c>appsetting</c>) or number, as a
    /// flat list in which each names the component it belongs to; <see langword="null"/> for all.
    /// </param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The components.</returns>
    /// <exception cref="InputException">No component type has that name.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public async Task<ComponentListing> ListAsync(string solution, string? type, CancellationToken cancellationToken)
    {
        var target = await new SolutionService(_client).GetAsync(solution, cancellationToken).ConfigureAwait(false);
        var only = type is null ? null : await TypeNumbersAsync(type, cancellationToken).ConfigureAwait(false);
        var rows = await _client.GetCollectionAsync<ComponentRow>(
            $"solutioncomponents?$select={RowColumns}&$filter=_solutionid_value eq {target.Id}", cancellationToken).ConfigureAwait(false);

        var tree = new ComponentTree(rows);
        var listed = only is null ? rows : [.. rows.Where(row => only.Contains(row.ComponentType))];
        var named = listed.Concat(listed.Select(tree.RootOf).OfType<ComponentRow>()).DistinctBy(row => row.Id).ToList();
        var types = await TypesAsync(named.Select(row => row.ComponentType), cancellationToken).ConfigureAwait(false);
        var names = await NamesAsync(named, types, tree, cancellationToken).ConfigureAwait(false);

        ListedComponent Entry(ComponentRow row, ComponentParent? parent, IReadOnlyList<ListedComponent>? components)
        {
            var name = names.GetValueOrDefault(row.Id);
            return new ListedComponent(
                types.GetValueOrDefault(row.ComponentType)?.Name, row.ComponentType, row.ObjectId, name?.Name, name?.DisplayName, Behavior(row), parent, components);
        }

        ListedComponent Nested(ComponentRow row)
        {
            var below = Sorted(tree.Below(row).Select(Nested));
            return Entry(row, null, below.Count == 0 ? null : below);
        }

        ComponentParent? Parent(ComponentRow row) => tree.RootOf(row) is { } root
            ? new ComponentParent(types.GetValueOrDefault(root.ComponentType)?.Name, root.ComponentType, root.ObjectId, names.GetValueOrDefault(root.Id)?.Name)
            : null;

        var components = only is null
            ? Sorted(rows.Where(row => tree.RootOf(row) is null).Select(Nested))
            : Sorted(listed.Select(row => Entry(row, Parent(row), null)));
        return new ComponentListing(target.UniqueName, components);
    }

    private static List<ListedComponent> Sorted(IEnumerable<ListedComponent> components) =>
    [
        .. components
            .OrderBy(c => c.ComponentType)
            .ThenBy(c => c.Parent?.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Id),
    ];

    private static TableBehavior? Behavior(ComponentRow row) => row.ComponentType != SolutionComponents.Entity ? null : row.RootComponentBehavior switch
    {
        0 => TableBehavior.All,
        1 => TableBehavior.WithoutSubcomponents,
        2 => TableBehavior.Shell,
        _ => null,
    };

    private static IEnumerable<string> Filters(string column, IEnumerable<string> values) =>
        values.Distinct(StringComparer.Ordinal).Chunk(ValuesPerFilter).Select(chunk => string.Join(" or ", chunk.Select(value => $"{column} eq {value}")));

    private static IEnumerable<string> Filters(string column, IEnumerable<Guid> ids) => Filters(column, ids.Select(id => id.ToString()));

    // sitemaps answers an 'or' filter with one of the records only, and In with all of them
    private static IEnumerable<string> InFilters(string column, IEnumerable<Guid> ids) =>
        ids.Distinct().Chunk(ValuesPerFilter).Select(chunk =>
            $"Microsoft.Dynamics.CRM.In(PropertyName='{column}',PropertyValues=[{string.Join(",", chunk.Select(id => $"'{id}'"))}])");

    // a source the user may not read, or that is missing or cannot be queried, leaves its components without names
    private static bool Unreadable(DataverseException exception) =>
        exception.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound;

    private async Task<HashSet<int>> TypeNumbersAsync(string type, CancellationToken cancellationToken)
    {
        if (int.TryParse(type, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return [number];
        }

        var numbers = ComponentTypes.Fixed.Values.Where(t => t.Name.Equals(type, StringComparison.OrdinalIgnoreCase)).Select(t => t.Number).ToHashSet();
        if (numbers.Count == 0)
        {
            var definitions = await _client.GetCollectionAsync<DefinitionRecord>(
                $"solutioncomponentdefinitions?$select={DefinitionColumns}&$filter=primaryentityname eq {ODataLiteral.String(type.ToLowerInvariant())}",
                cancellationToken).ConfigureAwait(false);
            numbers = [.. definitions.Select(d => d.Type)];
        }

        return numbers.Count > 0
            ? numbers
            : throw new InputException(
                $"'{type}' is not a component type. Use a type name such as table, form, view, webResource, modelDrivenApp or appsetting, or a component type number.");
    }

    private async Task<Dictionary<int, ComponentType>> TypesAsync(IEnumerable<int> numbers, CancellationToken cancellationToken)
    {
        var types = new Dictionary<int, ComponentType>();
        var defined = new List<int>();
        foreach (var number in numbers.Distinct())
        {
            if (ComponentTypes.Fixed.TryGetValue(number, out var type))
            {
                types[number] = type;
            }
            else
            {
                defined.Add(number);
            }
        }

        foreach (var filter in Filters("solutioncomponenttype", defined.Select(n => n.ToString(CultureInfo.InvariantCulture))))
        {
            var definitions = await ReadOrSkipAsync<DefinitionRecord>(
                $"solutioncomponentdefinitions?$select={DefinitionColumns}&$filter={filter}", cancellationToken).ConfigureAwait(false);
            foreach (var definition in definitions.Where(d => !string.IsNullOrEmpty(d.Table)))
            {
                types[definition.Type] = ComponentTypes.Defined(definition.Type, definition.Table!);
            }
        }

        return types;
    }

    private async Task<Dictionary<Guid, ComponentName>> NamesAsync(
        IReadOnlyList<ComponentRow> rows,
        Dictionary<int, ComponentType> types,
        ComponentTree tree,
        CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, ComponentName>();
        var bySource = rows.ToLookup(row => types.GetValueOrDefault(row.ComponentType)?.Source ?? NameSource.None);

        void Assign(IEnumerable<ComponentRow> named, IReadOnlyDictionary<Guid, ComponentName> found)
        {
            foreach (var row in named)
            {
                if (found.TryGetValue(row.ObjectId, out var name))
                {
                    names[row.Id] = name;
                }
            }
        }

        var tables = bySource[NameSource.Table].ToList();
        var tableNames = new Dictionary<Guid, ComponentName>();
        foreach (var filter in Filters("MetadataId", tables.Select(row => row.ObjectId)))
        {
            foreach (var table in await ReadOrSkipAsync<MetadataRecord>($"EntityDefinitions?$select={PartColumns}&$filter={filter}", cancellationToken).ConfigureAwait(false))
            {
                tableNames[table.MetadataId] = table.ToName();
            }
        }

        Assign(tables, tableNames);
        Assign(bySource[NameSource.Column], await TablePartsAsync(bySource[NameSource.Column], "Attributes", tree, cancellationToken).ConfigureAwait(false));
        Assign(bySource[NameSource.Key], await TablePartsAsync(bySource[NameSource.Key], "Keys", tree, cancellationToken).ConfigureAwait(false));

        var relationships = bySource[NameSource.Relationship].ToList();
        var relationshipNames = new Dictionary<Guid, ComponentName>();
        foreach (var filter in Filters("MetadataId", relationships.Select(row => row.ObjectId)))
        {
            var found = await ReadOrSkipAsync<MetadataRecord>($"RelationshipDefinitions?$select=SchemaName,MetadataId&$filter={filter}", cancellationToken)
                .ConfigureAwait(false);
            foreach (var relationship in found)
            {
                relationshipNames[relationship.MetadataId] = relationship.ToName();
            }
        }

        Assign(relationships, relationshipNames);

        // global choices cannot be filtered, so each is read on its own
        var choices = bySource[NameSource.Choice].ToList();
        var choiceNames = new Dictionary<Guid, ComponentName>();
        foreach (var id in choices.Select(row => row.ObjectId).Distinct())
        {
            if (await ReadOneOrSkipAsync<MetadataRecord>($"GlobalOptionSetDefinitions({id})?$select=Name,DisplayName", cancellationToken).ConfigureAwait(false) is { } choice)
            {
                choiceNames[id] = choice.ToName();
            }
        }

        Assign(choices, choiceNames);

        foreach (var (records, found) in await RecordsAsync(bySource[NameSource.Record], types, cancellationToken).ConfigureAwait(false))
        {
            Assign(records, found);
        }

        return names;
    }

    private async Task<Dictionary<Guid, ComponentName>> TablePartsAsync(
        IEnumerable<ComponentRow> rows,
        string collection,
        ComponentTree tree,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<Guid, ComponentName>();
        foreach (var byTable in rows.GroupBy(tree.TableOf))
        {
            if (byTable.Key is not { } tableId)
            {
                continue;
            }

            foreach (var filter in Filters("MetadataId", byTable.Select(row => row.ObjectId)))
            {
                var parts = await ReadOrSkipAsync<MetadataRecord>(
                    $"EntityDefinitions({tableId})/{collection}?$select={PartColumns}&$filter={filter}", cancellationToken).ConfigureAwait(false);
                foreach (var part in parts)
                {
                    found[part.MetadataId] = part.ToName();
                }
            }
        }

        return found;
    }

    private async Task<List<(List<ComponentRow> Rows, Dictionary<Guid, ComponentName> Found)>> RecordsAsync(
        IEnumerable<ComponentRow> rows,
        Dictionary<int, ComponentType> types,
        CancellationToken cancellationToken)
    {
        var byTable = rows.GroupBy(row => types[row.ComponentType].Table!, StringComparer.Ordinal).ToList();
        var tables = new Dictionary<string, TableRecord>(StringComparer.Ordinal);
        foreach (var filter in Filters("LogicalName", byTable.Select(group => ODataLiteral.String(group.Key))))
        {
            var found = await ReadOrSkipAsync<TableRecord>(
                $"EntityDefinitions?$select=LogicalName,EntitySetName,PrimaryIdAttribute,PrimaryNameAttribute&$filter={filter}", cancellationToken).ConfigureAwait(false);
            foreach (var table in found)
            {
                tables[table.LogicalName] = table;
            }
        }

        var results = new List<(List<ComponentRow>, Dictionary<Guid, ComponentName>)>();
        foreach (var group in byTable)
        {
            var names = new Dictionary<Guid, ComponentName>();
            results.Add(([.. group], names));
            if (!tables.TryGetValue(group.Key, out var table)
                || (NameColumns.GetValueOrDefault(group.Key) ?? (table.PrimaryNameAttribute is { } primary ? new RecordName([primary]) : null)) is not { } source)
            {
                continue;
            }

            var columns = string.Join(",", source.Columns);
            var select = source.Through is null
                ? $"$select={table.PrimaryIdAttribute},{columns}"
                : $"$select={table.PrimaryIdAttribute}&$expand={source.Through}($select={columns})";
            foreach (var filter in InFilters(table.PrimaryIdAttribute, group.Select(row => row.ObjectId)))
            {
                var records = await ReadOrSkipAsync<JsonElement>($"{table.EntitySetName}?{select}&$filter={filter}", cancellationToken).ConfigureAwait(false);
                foreach (var record in records)
                {
                    if (record.TryGetProperty(table.PrimaryIdAttribute, out var id) && id.TryGetGuid(out var recordId))
                    {
                        names[recordId] = new ComponentName(source.Read(record), null);
                    }
                }
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<T>> ReadOrSkipAsync<T>(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await _client.GetCollectionAsync<T>(path, cancellationToken).ConfigureAwait(false);
        }
        catch (DataverseException exception) when (Unreadable(exception))
        {
            return [];
        }
    }

    private async Task<T?> ReadOneOrSkipAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await _client.GetAsync<T>(path, cancellationToken).ConfigureAwait(false);
        }
        catch (DataverseException exception) when (Unreadable(exception))
        {
            return null;
        }
    }

    /// <summary>The rows of a solution and the root each one belongs to.</summary>
    private sealed class ComponentTree
    {
        private readonly Dictionary<Guid, ComponentRow> _rows;
        private readonly ILookup<Guid, ComponentRow> _below;

        internal ComponentTree(IReadOnlyList<ComponentRow> rows)
        {
            _rows = rows.ToDictionary(row => row.Id);
            _below = rows.Where(row => RootOf(row) is not null).ToLookup(row => row.RootId!.Value);
        }

        internal ComponentRow? RootOf(ComponentRow row) =>
            row.RootId is { } id && id != row.Id && _rows.TryGetValue(id, out var root) ? root : null;

        internal IEnumerable<ComponentRow> Below(ComponentRow row) => _below[row.Id];

        internal Guid? TableOf(ComponentRow row) =>
            RootOf(row) is { ComponentType: SolutionComponents.Entity } table ? table.ObjectId : null;
    }

    /// <summary>The columns of a table that name its records, or of a record they refer to.</summary>
    /// <param name="Columns">The columns that may hold the name; the first one with a value names the record.</param>
    /// <param name="Through">The navigation property to the record holding the columns, or <see langword="null"/> for the record itself.</param>
    private sealed record RecordName(IReadOnlyList<string> Columns, string? Through = null)
    {
        internal string? Read(JsonElement record)
        {
            var holder = record;
            if (Through is not null && !(record.TryGetProperty(Through, out holder) && holder.ValueKind == JsonValueKind.Object))
            {
                return null;
            }

            return Columns
                .Select(column => holder.TryGetProperty(column, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null)
                .FirstOrDefault(name => !string.IsNullOrEmpty(name));
        }
    }

    private sealed record ComponentName(string? Name, string? DisplayName);

    private sealed class ComponentRow
    {
        [JsonPropertyName("solutioncomponentid")]
        public Guid Id { get; set; }

        [JsonPropertyName("componenttype")]
        public int ComponentType { get; set; }

        [JsonPropertyName("objectid")]
        public Guid ObjectId { get; set; }

        [JsonPropertyName("rootcomponentbehavior")]
        public int? RootComponentBehavior { get; set; }

        [JsonPropertyName("rootsolutioncomponentid")]
        public Guid? RootId { get; set; }
    }

    private sealed class DefinitionRecord
    {
        [JsonPropertyName("solutioncomponenttype")]
        public int Type { get; set; }

        [JsonPropertyName("primaryentityname")]
        public string? Table { get; set; }
    }

    private sealed class MetadataRecord
    {
        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }

        [JsonPropertyName("LogicalName")]
        public string? LogicalName { get; set; }

        [JsonPropertyName("SchemaName")]
        public string? SchemaName { get; set; }

        [JsonPropertyName("Name")]
        public string? Name { get; set; }

        [JsonPropertyName("DisplayName")]
        public LabelRecord? DisplayName { get; set; }

        internal ComponentName ToName() => new(LogicalName ?? Name ?? SchemaName, DisplayName?.Text);
    }

    private sealed class TableRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("EntitySetName")]
        public string EntitySetName { get; set; } = string.Empty;

        [JsonPropertyName("PrimaryIdAttribute")]
        public string PrimaryIdAttribute { get; set; } = string.Empty;

        [JsonPropertyName("PrimaryNameAttribute")]
        public string? PrimaryNameAttribute { get; set; }
    }
}
