namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>What a column means for the declarations, beyond its TypeScript type.</summary>
internal enum ColumnKind
{
    /// <summary>Nothing special.</summary>
    Plain,

    /// <summary>A choice, status or status reason.</summary>
    Choice,

    /// <summary>A choice with several values.</summary>
    MultiChoice,

    /// <summary>An amount of money, which comes with a currency.</summary>
    Money,

    /// <summary>A unique identifier.</summary>
    Id,

    /// <summary>A reference to another record.</summary>
    Lookup,

    /// <summary>A decimal number.</summary>
    Decimal,
}

/// <summary>The options of a choice.</summary>
/// <param name="Name">The name of the enum.</param>
/// <param name="Options">The names and values of its members, ordered by value.</param>
internal sealed record ChoiceModel(string Name, IReadOnlyList<(string Name, int Value)> Options);

/// <summary>A column.</summary>
/// <param name="Name">The logical name.</param>
/// <param name="Type">The TypeScript type of its value.</param>
/// <param name="Kind">What it means for the declarations.</param>
/// <param name="Targets">The logical names of the tables a lookup refers to; <see langword="null"/> for other columns.</param>
/// <param name="CanCreate">Whether it can be set when a record is created.</param>
/// <param name="CanUpdate">Whether it can be changed.</param>
internal sealed record ColumnModel(string Name, string Type, ColumnKind Kind, IReadOnlyList<string>? Targets, bool CanCreate, bool CanUpdate);

/// <summary>A relationship, seen from one of its tables.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="ColumnName">The logical name of this table's column.</param>
/// <param name="RelatedSetName">The entity set name of the other table.</param>
/// <param name="RelatedSchemaName">The schema name of the other table.</param>
/// <param name="NavigationProperty">The navigation property on this table.</param>
/// <param name="IsLookup">Whether this table holds the lookup, so that there is one related record at most.</param>
internal sealed record RelationshipModel(
    string SchemaName, string ColumnName, string RelatedSetName, string RelatedSchemaName, string NavigationProperty, bool IsLookup);

/// <summary>A table.</summary>
/// <param name="LogicalName">The logical name.</param>
/// <param name="SchemaName">The schema name.</param>
/// <param name="EntitySetName">The entity set name, if it has one.</param>
/// <param name="IdColumn">The logical name of the primary key.</param>
/// <param name="HasForms">Whether forms are read for it.</param>
/// <param name="Columns">The columns.</param>
/// <param name="Choices">The choices its columns use.</param>
/// <param name="Relationships">The relationships, also those to tables that are not generated.</param>
internal sealed record TableModel(
    string LogicalName,
    string SchemaName,
    string? EntitySetName,
    string IdColumn,
    bool HasForms,
    IReadOnlyList<ColumnModel> Columns,
    IReadOnlyList<ChoiceModel> Choices,
    IReadOnlyList<RelationshipModel> Relationships);

/// <summary>A form as Dataverse stores it.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Table">The logical name of its table.</param>
/// <param name="Type">The form type, such as 2 for a main form.</param>
/// <param name="Name">The name, in the language of the declarations.</param>
/// <param name="FormXml">The <c>formxml</c>.</param>
internal sealed record FormSource(Guid Id, string Table, int Type, string Name, string FormXml);

/// <summary>Everything the declarations are made from.</summary>
/// <param name="Tables">The tables, ordered by logical name.</param>
/// <param name="Forms">Their forms.</param>
/// <param name="Processes">The <c>clientdata</c> of the business process flows.</param>
/// <param name="Images">The names of the image web resources.</param>
/// <param name="Languages">The language codes the environment supports.</param>
internal sealed record EnvironmentModel(
    IReadOnlyList<TableModel> Tables,
    IReadOnlyList<FormSource> Forms,
    IReadOnlyList<string> Processes,
    IReadOnlyList<string> Images,
    IReadOnlyList<int> Languages);
