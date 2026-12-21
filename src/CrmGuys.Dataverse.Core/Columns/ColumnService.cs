using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Choices;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>Adds columns to tables and changes the labels of existing columns.</summary>
public sealed class ColumnService
{
    private const string DisplayNameProperty = "DisplayName";
    private const string DescriptionProperty = "Description";

    private static readonly string[] CustomerTargets = ["account", "contact"];

    // keeps the texts of the languages a change does not name
    private static readonly Dictionary<string, string> MergeLabels = new() { ["MSCRM.MergeLabels"] = "true" };

    private readonly DataverseClient _client;
    private readonly TableService _tables;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public ColumnService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _tables = new TableService(client);
    }

    /// <summary>
    /// Adds a column to a table in the context's solution. Before it creates the column, it adds the
    /// table, and the tables a lookup refers to, to the solution as a shell when the solution does
    /// not hold them yet. When the table has a column with the schema name already, it is left
    /// unchanged and only added to the solution, with its relationships, if it is not in it.
    /// </summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="column">The values of the column.</param>
    /// <param name="context">The solution, prefix and languages to use.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The column, whether it was created and which tables were added as a shell.</returns>
    /// <exception cref="InputException">A value breaks the rules; nothing was sent.</exception>
    /// <exception cref="SchemaConflictException">The table has a column with the schema name, but of another kind.</exception>
    /// <exception cref="DataverseException">The table or a referenced table or global choice does not exist, or a request failed.</exception>
    public async Task<SchemaChange<Column>> AddAsync(string table, NewColumn column, SchemaContext context, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(context);
        ColumnPayloads.Validate(column, context);

        var owner = await _tables.GetAsync(table, cancellationToken).ConfigureAwait(false);
        var existing = await FindAttributeAsync(owner, column.SchemaName, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (!string.Equals(existing.AttributeTypeName?.Value, column.AttributeTypeName, StringComparison.Ordinal))
            {
                throw new SchemaConflictException(
                    $"Table '{owner.LogicalName}' has a column '{existing.LogicalName}' already, of type {existing.AttributeTypeName?.Value}, not a {column.Kind} column.");
            }

            var added = await EnsureInSolutionAsync(owner, existing, column.HasRelationships, context, cancellationToken).ConfigureAwait(false);
            return Change(owner, existing.LogicalName, existing.SchemaName, column, existing.MetadataId, created: false, added, context);
        }

        var targets = await TargetTablesAsync(column, cancellationToken).ConfigureAwait(false);
        var globalChoiceId = await GlobalChoiceIdAsync(column, cancellationToken).ConfigureAwait(false);
        var shells = await AddShellsAsync([owner, .. targets], context, cancellationToken).ConfigureAwait(false);
        var id = column switch
        {
            NewLookupColumn lookup => await CreateLookupAsync(owner, lookup, targets[0], context, cancellationToken).ConfigureAwait(false),
            NewCustomerColumn => await CreateMultiTableLookupAsync(owner, column, targets, "CreateCustomerRelationships", context, cancellationToken)
                .ConfigureAwait(false),
            NewPolymorphicColumn => await CreateMultiTableLookupAsync(owner, column, targets, "CreatePolymorphicLookupAttribute", context, cancellationToken)
                .ConfigureAwait(false),
            _ => await CreateAttributeAsync(owner, column, globalChoiceId, context, cancellationToken).ConfigureAwait(false),
        };
        return Change(owner, column.SchemaName, column.SchemaName, column, id, created: true, added: false, context) with { TablesAddedToSolution = shells };
    }

    /// <summary>
    /// Changes the display name or description of an existing column in the languages given,
    /// keeps the texts of the other languages, and adds the column to the context's solution,
    /// with its table as a shell. Labels that have these texts already are left unchanged. The
    /// change reaches apps once the table is published.
    /// </summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="column">The logical name of the column.</param>
    /// <param name="displayName">The new display name texts, or <see langword="null"/> to leave the display name alone.</param>
    /// <param name="description">The new description texts, or <see langword="null"/> to leave the description alone.</param>
    /// <param name="context">The solution and languages to use.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The column, whether its labels changed and whether it was added to the solution.</returns>
    /// <exception cref="InputException">Neither label is given, or a label uses a language that is not provisioned; nothing was sent.</exception>
    /// <exception cref="LabelsNotAppliedException">Dataverse accepted the change but did not apply it.</exception>
    /// <exception cref="DataverseException">The table or column does not exist, or a request failed.</exception>
    public async Task<ColumnLabelChange> UpdateLabelsAsync(
        string table,
        string column,
        LabelText? displayName,
        LabelText? description,
        SchemaContext context,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        ArgumentNullException.ThrowIfNull(context);
        if (displayName is null && description is null)
        {
            throw new InputException("Give a display name, a description or both to change.");
        }

        var wanted = new Dictionary<string, IReadOnlyDictionary<int, string>>();
        if (displayName is not null)
        {
            wanted[DisplayNameProperty] = context.Languages.ResolveChange(displayName, "display name").Texts;
        }

        if (description is not null)
        {
            wanted[DescriptionProperty] = context.Languages.ResolveChange(description, "description").Texts;
        }

        var owner = await _tables.GetAsync(table, cancellationToken).ConfigureAwait(false);
        var found = await FindAttributeAsync(owner, column, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Table '{owner.LogicalName}' has no column '{column}' in {_client.Connection.Environment}.");
        var path = $"EntityDefinitions({owner.MetadataId})/Attributes({found.MetadataId})";
        var definition = await _client.GetAsync<JsonObject>(path, cancellationToken).ConfigureAwait(false);
        var changed = Unchanged(definition, wanted).Count > 0;
        if (changed)
        {
            await _client.ReplaceAsync(path, Replacement(definition, wanted), MergeLabels, longRunning: true, cancellationToken).ConfigureAwait(false);

            // Dataverse answers 204 also when it ignores a label, so only reading it back proves the change
            var after = await _client.GetAsync<JsonObject>(path, cancellationToken).ConfigureAwait(false);
            var unchanged = Unchanged(after, wanted);
            if (unchanged.Count > 0)
            {
                throw new LabelsNotAppliedException(
                    owner.LogicalName, found.LogicalName, unchanged, Flag(after["IsRenameable"]?["Value"]), Flag(after["IsLogical"]));
            }
        }

        var addition = await new SolutionComponentService(_client)
            .AddColumnAsync(context.Solution, owner, found.MetadataId, found.LogicalName, cancellationToken).ConfigureAwait(false);
        return new ColumnLabelChange(
            owner.LogicalName,
            found.LogicalName,
            found.MetadataId,
            wanted.GetValueOrDefault(DisplayNameProperty),
            wanted.GetValueOrDefault(DescriptionProperty),
            changed,
            addition.AddedToSolution,
            addition.TableAddedToSolution,
            context.Solution.UniqueName);
    }

    private static SchemaChange<Column> Change(
        Table owner,
        string logicalName,
        string schemaName,
        NewColumn column,
        Guid id,
        bool created,
        bool added,
        SchemaContext context) =>
        new(new Column(owner.LogicalName, logicalName, schemaName, column.Kind, id), created, added, context.Solution.UniqueName);

    private async Task<List<Table>> TargetTablesAsync(NewColumn column, CancellationToken cancellationToken)
    {
        IEnumerable<string> names = column switch
        {
            NewLookupColumn lookup => [lookup.TargetTable],
            NewCustomerColumn => CustomerTargets,
            NewPolymorphicColumn polymorphic => polymorphic.TargetTables.Distinct(StringComparer.OrdinalIgnoreCase),
            _ => [],
        };
        var targets = new List<Table>();
        foreach (var name in names)
        {
            targets.Add(await _tables.GetAsync(name, cancellationToken).ConfigureAwait(false));
        }

        return targets;
    }

    private async Task<Guid?> GlobalChoiceIdAsync(NewColumn column, CancellationToken cancellationToken)
    {
        var globalChoice = column switch
        {
            NewChoiceColumn { GlobalChoice: { } name } => name,
            NewMultiChoiceColumn { GlobalChoice: { } name } => name,
            _ => null,
        };
        return globalChoice is null
            ? null
            : (await new ChoiceService(_client).GetAsync(globalChoice, cancellationToken).ConfigureAwait(false)).MetadataId;
    }

    // Creating a column in a solution adds a missing table with its properties, so an import would
    // overwrite them. A table that is in the solution as a shell first stays a shell.
    private async Task<IReadOnlyList<string>> AddShellsAsync(IEnumerable<Table> tables, SchemaContext context, CancellationToken cancellationToken)
    {
        var added = new List<string>();
        foreach (var table in tables.DistinctBy(t => t.MetadataId))
        {
            if (await SolutionComponents.ContainsAsync(_client, context.Solution, table.MetadataId, SolutionComponents.Entity, null, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            var shell = new ComponentAdd(RequiredComponents: false, Subcomponents: false, Metadata: false);
            await SolutionComponents.AddAsync(_client, context.Solution, table.MetadataId, SolutionComponents.Entity, shell, cancellationToken).ConfigureAwait(false);
            added.Add(table.LogicalName);
        }

        return added;
    }

    private async Task<Guid> CreateAttributeAsync(Table owner, NewColumn column, Guid? globalChoiceId, SchemaContext context, CancellationToken cancellationToken)
    {
        var payload = ColumnPayloads.Attribute(column, context, globalChoiceId);
        return await _client.CreateForIdAsync($"EntityDefinitions({owner.MetadataId})/Attributes", payload, context.SolutionHeader(), longRunning: true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Guid> CreateLookupAsync(Table owner, NewLookupColumn column, Table target, SchemaContext context, CancellationToken cancellationToken)
    {
        var payload = ColumnPayloads.LookupRelationship(column with { TargetTable = target.LogicalName }, owner.LogicalName, target.PrimaryIdAttribute, context);
        await _client.CreateForIdAsync("RelationshipDefinitions", payload, context.SolutionHeader(), longRunning: true, cancellationToken).ConfigureAwait(false);
        var created = await FindAttributeAsync(owner, column.SchemaName, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Dataverse created the relationship of lookup '{column.SchemaName}', but the column cannot be read.");
        return created.MetadataId;
    }

    private async Task<Guid> CreateMultiTableLookupAsync(
        Table owner,
        NewColumn column,
        IReadOnlyList<Table> targets,
        string action,
        SchemaContext context,
        CancellationToken cancellationToken)
    {
        var parameters = ColumnPayloads.MultiTableLookup(column, owner.LogicalName, [.. targets.Select(t => (t.LogicalName, t.PrimaryIdAttribute))], context);
        var result = await _client.InvokeAsync<LookupActionResult>(action, parameters, longRunning: true, cancellationToken).ConfigureAwait(false);
        return result.AttributeId;
    }

    private async Task<bool> EnsureInSolutionAsync(
        Table owner,
        AttributeRecord attribute,
        bool hasRelationships,
        SchemaContext context,
        CancellationToken cancellationToken)
    {
        var added = await SolutionComponents.EnsureAsync(_client, context, attribute.MetadataId, SolutionComponents.Attribute, owner.MetadataId, cancellationToken)
            .ConfigureAwait(false);
        if (!hasRelationships)
        {
            return added;
        }

        var relationships = await _client.GetCollectionAsync<RelationshipRecord>(
            $"EntityDefinitions({owner.MetadataId})/ManyToOneRelationships?$select=MetadataId,SchemaName&$filter=ReferencingAttribute eq {ODataLiteral.String(attribute.LogicalName)}",
            cancellationToken).ConfigureAwait(false);
        foreach (var relationship in relationships)
        {
            added |= await SolutionComponents.EnsureAsync(_client, context, relationship.MetadataId, SolutionComponents.Relationship, owner.MetadataId, cancellationToken)
                .ConfigureAwait(false);
        }

        return added;
    }

    private static SortedDictionary<int, string> Texts(JsonObject definition, string property)
    {
        var texts = new SortedDictionary<int, string>();
        foreach (var label in definition[property]?["LocalizedLabels"] as JsonArray ?? new JsonArray())
        {
            if (label?["LanguageCode"] is JsonValue code && code.TryGetValue<int>(out var language) && label["Label"]?.GetValue<string>() is { } text)
            {
                texts[language] = text;
            }
        }

        return texts;
    }

    // The languages whose text differs from the wanted one, by label as the result names it.
    private static Dictionary<string, IReadOnlyList<int>> Unchanged(JsonObject definition, Dictionary<string, IReadOnlyDictionary<int, string>> wanted)
    {
        var unchanged = new Dictionary<string, IReadOnlyList<int>>();
        foreach (var (property, texts) in wanted)
        {
            var current = Texts(definition, property);
            var differing = texts.Where(t => !string.Equals(current.GetValueOrDefault(t.Key), t.Value, StringComparison.Ordinal)).Select(t => t.Key).ToList();
            if (differing.Count > 0)
            {
                unchanged[property == DisplayNameProperty ? "displayName" : "description"] = differing;
            }
        }

        return unchanged;
    }

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    // The definition as read, without the annotations of the response. A changed label carries the
    // text of every language: when the base language is missing, Dataverse overwrites its text with
    // the one sent, despite MSCRM.MergeLabels.
    private static JsonObject Replacement(JsonObject definition, Dictionary<string, IReadOnlyDictionary<int, string>> wanted)
    {
        var body = (JsonObject)definition.DeepClone();
        foreach (var name in body.Select(p => p.Key).Where(k => k.Contains('@', StringComparison.Ordinal) && k != "@odata.type").ToList())
        {
            body.Remove(name);
        }

        foreach (var (property, texts) in wanted)
        {
            var merged = Texts(definition, property);
            foreach (var (language, text) in texts)
            {
                merged[language] = text;
            }

            var labels = new JsonArray([.. merged.Select(t => (JsonNode)new JsonObject { ["Label"] = t.Value, ["LanguageCode"] = t.Key })]);
            body[property] = new JsonObject { ["LocalizedLabels"] = labels };
        }

        return body;
    }

    private async Task<AttributeRecord?> FindAttributeAsync(Table owner, string schemaName, CancellationToken cancellationToken)
    {
        var path = $"EntityDefinitions({owner.MetadataId})/Attributes?$select=LogicalName,SchemaName,MetadataId,AttributeTypeName"
            + $"&$filter=LogicalName eq {ODataLiteral.String(schemaName.ToLowerInvariant())}";
        var records = await _client.GetCollectionAsync<AttributeRecord>(path, cancellationToken).ConfigureAwait(false);
        return records.Count == 0 ? null : records[0];
    }

    private sealed class AttributeRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }

        [JsonPropertyName("AttributeTypeName")]
        public ValueRecord? AttributeTypeName { get; set; }
    }

    private sealed class RelationshipRecord
    {
        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }
    }

    private sealed class LookupActionResult
    {
        [JsonPropertyName("AttributeId")]
        public Guid AttributeId { get; set; }
    }
}
