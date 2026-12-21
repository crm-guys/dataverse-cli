using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Choices;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>Adds columns to tables.</summary>
public sealed class ColumnService
{
    private static readonly string[] CustomerTargets = ["account", "contact"];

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
