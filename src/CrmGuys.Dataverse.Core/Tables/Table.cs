using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Core.Tables;

/// <summary>A table in a Dataverse environment.</summary>
/// <param name="LogicalName">The logical name, such as <c>cts_project</c>.</param>
/// <param name="SchemaName">The schema name.</param>
/// <param name="EntitySetName">The name of the table's entity set in the Web API, such as <c>cts_projects</c>.</param>
/// <param name="MetadataId">The metadata ID.</param>
/// <param name="PrimaryIdAttribute">The logical name of the primary key column.</param>
/// <param name="PrimaryNameAttribute">The logical name of the primary name column, if the table has one.</param>
/// <param name="IsCustom">Whether the table is a custom table.</param>
public sealed record Table(
    string LogicalName,
    string SchemaName,
    string EntitySetName,
    Guid MetadataId,
    string PrimaryIdAttribute,
    string? PrimaryNameAttribute,
    bool IsCustom);

/// <summary>Who owns the records of a table.</summary>
public enum TableOwnership
{
    /// <summary>Users and teams own the records.</summary>
    User,

    /// <summary>The organization owns the records.</summary>
    Organization,
}

/// <summary>The values of a table to create.</summary>
/// <param name="SchemaName">The schema name; see <see cref="Schema.SchemaNames"/> for the rules.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="PluralName">The plural display name.</param>
/// <param name="PrimaryColumnDisplayName">The display name of the primary name column.</param>
public sealed record NewTable(string SchemaName, LabelText DisplayName, LabelText PluralName, LabelText PrimaryColumnDisplayName)
{
    /// <summary>The largest maximum length of the primary name column.</summary>
    public const int MaxPrimaryColumnLength = 4000;

    /// <summary>Gets the description, if any.</summary>
    public LabelText? Description { get; init; }

    /// <summary>Gets who owns the records. Defaults to <see cref="TableOwnership.User"/>.</summary>
    public TableOwnership Ownership { get; init; } = TableOwnership.User;

    /// <summary>Gets the schema name of the primary name column; the table's schema name followed by <c>name</c> when <see langword="null"/>.</summary>
    public string? PrimaryColumnSchemaName { get; init; }

    /// <summary>Gets the maximum length of the primary name column, from 1 to <see cref="MaxPrimaryColumnLength"/>. Defaults to 100.</summary>
    public int PrimaryColumnMaxLength { get; init; } = 100;

    /// <summary>Gets whether records can have notes and attachments.</summary>
    public bool HasNotes { get; init; }

    /// <summary>Gets whether records can have activities.</summary>
    public bool HasActivities { get; init; }
}

/// <summary>A table with its columns, as <c>dv table metadata</c> reports it.</summary>
/// <param name="LogicalName">The logical name.</param>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name in the user's language, if any.</param>
/// <param name="DisplayNames">The display name in every language that has one, by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="PluralName">The plural display name in the user's language, if any.</param>
/// <param name="PluralNames">The plural display name in every language that has one, by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="Description">The description in the user's language, if any.</param>
/// <param name="Descriptions">The description in every language that has one, by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="EntitySetName">The name of the table's entity set in the Web API.</param>
/// <param name="MetadataId">The metadata ID.</param>
/// <param name="PrimaryIdAttribute">The logical name of the primary key column.</param>
/// <param name="PrimaryNameAttribute">The logical name of the primary name column, if any.</param>
/// <param name="Ownership">The ownership type as Dataverse names it, such as <c>UserOwned</c>.</param>
/// <param name="IsCustom">Whether the table is a custom table.</param>
/// <param name="Columns">The columns, ordered by logical name.</param>
public sealed record TableMetadata(
    string LogicalName,
    string SchemaName,
    string? DisplayName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? DisplayNames,
    string? PluralName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? PluralNames,
    string? Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Descriptions,
    string EntitySetName,
    Guid MetadataId,
    string PrimaryIdAttribute,
    string? PrimaryNameAttribute,
    string? Ownership,
    bool IsCustom,
    IReadOnlyList<ColumnMetadata> Columns);

/// <summary>A column of a table, as <c>dv table metadata</c> reports it.</summary>
/// <param name="LogicalName">The logical name.</param>
/// <param name="SchemaName">The schema name.</param>
/// <param name="Type">The column type as Dataverse names it, such as <c>String</c>, <c>Lookup</c> or <c>MultiSelectPicklist</c>.</param>
/// <param name="DisplayName">The display name in the user's language, if any.</param>
/// <param name="DisplayNames">The display name in every language that has one, by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="Description">The description in the user's language, if any.</param>
/// <param name="Descriptions">The description in every language that has one, by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="RequiredLevel">The required level as Dataverse names it, such as <c>None</c> or <c>ApplicationRequired</c>.</param>
/// <param name="IsCustom">Whether the column is a custom column.</param>
/// <param name="IsValidForCreate">Whether a value can be set when a record is created.</param>
/// <param name="IsValidForUpdate">Whether the value can be changed when a record is updated.</param>
/// <param name="AttributeOf">The column this one belongs to, such as the lookup of its name column, or <see langword="null"/>.</param>
/// <param name="IsManaged">Whether the column came with a managed solution.</param>
/// <param name="IsCustomizable">Whether the column can be changed.</param>
/// <param name="IsRenameable">Whether the column's display name can be changed.</param>
public sealed record ColumnMetadata(
    string LogicalName,
    string SchemaName,
    string? Type,
    string? DisplayName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? DisplayNames,
    string? Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Descriptions,
    string? RequiredLevel,
    bool IsCustom,
    bool IsValidForCreate,
    bool IsValidForUpdate,
    string? AttributeOf,
    bool IsManaged,
    bool IsCustomizable,
    bool IsRenameable);
