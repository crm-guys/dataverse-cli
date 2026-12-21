using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tables;

/// <summary>Creates, reads and deletes tables.</summary>
public sealed class TableService
{
    private const string Columns = "LogicalName,SchemaName,EntitySetName,MetadataId,PrimaryIdAttribute,PrimaryNameAttribute,IsCustomEntity";
    private const string MetadataColumns = Columns + ",DisplayName,DisplayCollectionName,Description,OwnershipType";
    private const string AttributeColumns =
        "LogicalName,SchemaName,AttributeTypeName,DisplayName,Description,RequiredLevel,IsCustomAttribute,IsValidForCreate,IsValidForUpdate,AttributeOf," +
        "IsManaged,IsCustomizable,IsRenameable";

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public TableService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Finds a table by logical name.</summary>
    /// <param name="logicalName">The logical name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The table, or <see langword="null"/> when none has that logical name.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<Table?> FindAsync(string logicalName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        var path = $"EntityDefinitions?$select={Columns}&$filter=LogicalName eq {ODataLiteral.String(logicalName.ToLowerInvariant())}";
        var records = await _client.GetCollectionAsync<TableRecord>(path, cancellationToken).ConfigureAwait(false);
        return records.Count == 0 ? null : records[0].ToTable();
    }

    /// <summary>Gets a table by logical name.</summary>
    /// <param name="logicalName">The logical name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The table.</returns>
    /// <exception cref="DataverseException">No table has that logical name, or the request failed.</exception>
    public async Task<Table> GetAsync(string logicalName, CancellationToken cancellationToken) =>
        await FindAsync(logicalName, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Table '{logicalName}' does not exist in {_client.Connection.Environment}.");

    /// <summary>Reads a table with its columns.</summary>
    /// <param name="logicalName">The logical name.</param>
    /// <param name="columns">The logical names of the columns to read; every column when <see langword="null"/> or empty.</param>
    /// <param name="allLanguages">Whether to add the labels and descriptions in every language.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The table and its columns.</returns>
    /// <exception cref="DataverseException">No table has that logical name, the table lacks a named column, or a request failed.</exception>
    public async Task<TableMetadata> GetMetadataAsync(
        string logicalName, IReadOnlyCollection<string>? columns, bool allLanguages, CancellationToken cancellationToken)
    {
        var table = await GetAsync(logicalName, cancellationToken).ConfigureAwait(false);
        var names = (columns ?? []).Select(c => c.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        var filter = names.Count == 0
            ? string.Empty
            : ";$filter=" + string.Join(" or ", names.Select(n => $"LogicalName eq {ODataLiteral.String(n)}"));
        var record = await _client.GetAsync<TableRecord>(
            $"EntityDefinitions({table.MetadataId})?$select={MetadataColumns}&$expand=Attributes($select={AttributeColumns}{filter})",
            cancellationToken).ConfigureAwait(false);
        var attributes = record.Attributes ?? [];
        var missing = names.Except(attributes.Select(a => a.LogicalName), StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            var list = string.Join(", ", missing.Select(n => $"'{n}'"));
            throw new DataverseException(
                $"Table '{table.LogicalName}' has no column{(missing.Count == 1 ? string.Empty : "s")} {list} in {_client.Connection.Environment}.");
        }

        return new TableMetadata(
            record.LogicalName,
            record.SchemaName,
            record.DisplayName?.Text,
            Texts(record.DisplayName, allLanguages),
            record.DisplayCollectionName?.Text,
            Texts(record.DisplayCollectionName, allLanguages),
            record.Description?.Text,
            Texts(record.Description, allLanguages),
            record.EntitySetName,
            record.MetadataId,
            record.PrimaryIdAttribute,
            record.PrimaryNameAttribute,
            record.OwnershipType,
            record.IsCustomEntity ?? false,
            [.. attributes.OrderBy(a => a.LogicalName, StringComparer.Ordinal).Select(a => a.ToColumn(allLanguages))]);
    }

    /// <summary>
    /// Creates a table with its primary name column in the context's solution. When a table with
    /// the schema name exists already, it is left unchanged and only added to the solution if it
    /// is not in it.
    /// </summary>
    /// <param name="table">The values of the table.</param>
    /// <param name="context">The solution, prefix and languages to use.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The table and whether it was created.</returns>
    /// <exception cref="InputException">A value breaks the rules; nothing was sent.</exception>
    /// <exception cref="DataverseException">A request failed.</exception>
    public async Task<SchemaChange<Table>> CreateAsync(NewTable table, SchemaContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(context);
        var payload = Payload(table, context);

        var existing = await FindAsync(table.SchemaName, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            var added = await SolutionComponents.EnsureAsync(_client, context, existing.MetadataId, SolutionComponents.Entity, null, cancellationToken)
                .ConfigureAwait(false);
            return new SchemaChange<Table>(existing, Created: false, added, context.Solution.UniqueName);
        }

        var id = await _client.CreateForIdAsync("EntityDefinitions", payload, context.SolutionHeader(), longRunning: true, cancellationToken).ConfigureAwait(false);
        var created = await _client.GetAsync<TableRecord>($"EntityDefinitions({id})?$select={Columns}", cancellationToken).ConfigureAwait(false);
        return new SchemaChange<Table>(created.ToTable(), Created: true, AddedToSolution: false, context.Solution.UniqueName);
    }

    /// <summary>Deletes a custom table with all its records. A table that does not exist is not an error.</summary>
    /// <param name="logicalName">The logical name.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The deleted table, or <see langword="null"/> when no table has that logical name.</returns>
    /// <exception cref="InputException">The table is not a custom table.</exception>
    /// <exception cref="DataverseException">A request failed, for example because other components depend on the table.</exception>
    public async Task<Table?> DeleteAsync(string logicalName, CancellationToken cancellationToken)
    {
        var table = await FindAsync(logicalName, cancellationToken).ConfigureAwait(false);
        if (table is null)
        {
            return null;
        }

        if (!table.IsCustom)
        {
            throw new InputException($"Table '{table.LogicalName}' is not a custom table; dv deletes only custom tables.");
        }

        await _client.DeleteAsync($"EntityDefinitions({table.MetadataId})", longRunning: true, cancellationToken).ConfigureAwait(false);
        return table;
    }

    private static Dictionary<string, object?> Payload(NewTable table, SchemaContext context)
    {
        SchemaNames.Validate(table.SchemaName, context.Prefix, "table");
        var primaryColumn = table.PrimaryColumnSchemaName ?? table.SchemaName + "name";
        SchemaNames.Validate(primaryColumn, context.Prefix, "primary column");
        if (table.PrimaryColumnMaxLength is < 1 or > NewTable.MaxPrimaryColumnLength)
        {
            throw new InputException($"The primary column's maximum length must be from 1 to {NewTable.MaxPrimaryColumnLength}, not {table.PrimaryColumnMaxLength}.");
        }

        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "Microsoft.Dynamics.CRM.EntityMetadata",
            ["SchemaName"] = table.SchemaName,
            ["DisplayName"] = context.Label(table.DisplayName, "display name"),
            ["DisplayCollectionName"] = context.Label(table.PluralName, "plural name"),
            ["OwnershipType"] = table.Ownership == TableOwnership.Organization ? "OrganizationOwned" : "UserOwned",
            ["IsActivity"] = false,
            ["HasNotes"] = table.HasNotes,
            ["HasActivities"] = table.HasActivities,
            ["Attributes"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["@odata.type"] = "Microsoft.Dynamics.CRM.StringAttributeMetadata",
                    ["IsPrimaryName"] = true,
                    ["SchemaName"] = primaryColumn,
                    ["DisplayName"] = context.Label(table.PrimaryColumnDisplayName, "primary column display name"),
                    ["RequiredLevel"] = RequiredLevels.ToMetadata(RequiredLevel.None),
                    ["MaxLength"] = table.PrimaryColumnMaxLength,
                    ["FormatName"] = new Dictionary<string, object?> { ["Value"] = "Text" },
                },
            },
        };
        if (table.Description is not null)
        {
            payload["Description"] = context.Label(table.Description, "description");
        }

        return payload;
    }

    private static IReadOnlyDictionary<int, string>? Texts(LabelRecord? label, bool allLanguages) =>
        allLanguages ? LabelRecord.Texts(label) : null;

    private static string? TypeName(string? attributeTypeName) =>
        attributeTypeName is not null && attributeTypeName.EndsWith("Type", StringComparison.Ordinal)
            ? attributeTypeName[..^"Type".Length]
            : attributeTypeName;

    private sealed class TableRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("EntitySetName")]
        public string EntitySetName { get; set; } = string.Empty;

        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }

        [JsonPropertyName("PrimaryIdAttribute")]
        public string PrimaryIdAttribute { get; set; } = string.Empty;

        [JsonPropertyName("PrimaryNameAttribute")]
        public string? PrimaryNameAttribute { get; set; }

        [JsonPropertyName("IsCustomEntity")]
        public bool? IsCustomEntity { get; set; }

        [JsonPropertyName("DisplayName")]
        public LabelRecord? DisplayName { get; set; }

        [JsonPropertyName("DisplayCollectionName")]
        public LabelRecord? DisplayCollectionName { get; set; }

        [JsonPropertyName("Description")]
        public LabelRecord? Description { get; set; }

        [JsonPropertyName("OwnershipType")]
        public string? OwnershipType { get; set; }

        [JsonPropertyName("Attributes")]
        public List<AttributeRecord>? Attributes { get; set; }

        public Table ToTable() => new(LogicalName, SchemaName, EntitySetName, MetadataId, PrimaryIdAttribute, PrimaryNameAttribute, IsCustomEntity ?? false);
    }

    private sealed class AttributeRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("AttributeTypeName")]
        public ValueRecord? AttributeTypeName { get; set; }

        [JsonPropertyName("DisplayName")]
        public LabelRecord? DisplayName { get; set; }

        [JsonPropertyName("RequiredLevel")]
        public ValueRecord? RequiredLevel { get; set; }

        [JsonPropertyName("IsCustomAttribute")]
        public bool? IsCustomAttribute { get; set; }

        [JsonPropertyName("IsValidForCreate")]
        public bool? IsValidForCreate { get; set; }

        [JsonPropertyName("IsValidForUpdate")]
        public bool? IsValidForUpdate { get; set; }

        [JsonPropertyName("AttributeOf")]
        public string? AttributeOf { get; set; }

        [JsonPropertyName("Description")]
        public LabelRecord? Description { get; set; }

        [JsonPropertyName("IsManaged")]
        public bool? IsManaged { get; set; }

        [JsonPropertyName("IsCustomizable")]
        public ManagedPropertyRecord? IsCustomizable { get; set; }

        [JsonPropertyName("IsRenameable")]
        public ManagedPropertyRecord? IsRenameable { get; set; }

        public ColumnMetadata ToColumn(bool allLanguages) => new(
            LogicalName,
            SchemaName,
            TypeName(AttributeTypeName?.Value),
            DisplayName?.Text,
            Texts(DisplayName, allLanguages),
            Description?.Text,
            Texts(Description, allLanguages),
            RequiredLevel?.Value,
            IsCustomAttribute ?? false,
            IsValidForCreate ?? false,
            IsValidForUpdate ?? false,
            AttributeOf,
            IsManaged ?? false,
            IsCustomizable?.Value ?? false,
            IsRenameable?.Value ?? false);
    }
}
