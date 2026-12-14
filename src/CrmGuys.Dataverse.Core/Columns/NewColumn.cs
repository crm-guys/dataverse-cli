using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>A column added to a table.</summary>
/// <param name="Table">The logical name of the table.</param>
/// <param name="LogicalName">The logical name of the column.</param>
/// <param name="SchemaName">The schema name of the column.</param>
/// <param name="Kind">The kind of column, as <see cref="NewColumn.Kind"/> names it, such as <c>text</c>.</param>
/// <param name="MetadataId">The metadata ID of the column.</param>
public sealed record Column(string Table, string LogicalName, string SchemaName, string Kind, Guid MetadataId);

/// <summary>The values common to every column to add. The derived records add the values of each kind.</summary>
/// <param name="SchemaName">The schema name; see <see cref="SchemaNames"/> for the rules.</param>
/// <param name="DisplayName">The display name.</param>
public abstract record NewColumn(string SchemaName, LabelText DisplayName)
{
    /// <summary>Gets the description, if any.</summary>
    public LabelText? Description { get; init; }

    /// <summary>Gets whether the column must have a value. Defaults to <see cref="Schema.RequiredLevel.None"/>.</summary>
    public RequiredLevel RequiredLevel { get; init; } = RequiredLevel.None;

    /// <summary>Gets the kind of column as <c>dv column add</c> names it, such as <c>text</c> or <c>lookup</c>.</summary>
    public abstract string Kind { get; }

    /// <summary>Gets the type name Dataverse reports for a column of this kind, such as <c>StringType</c>.</summary>
    internal abstract string AttributeTypeName { get; }

    /// <summary>Gets whether the column is a lookup, which Dataverse creates with relationships.</summary>
    internal virtual bool HasRelationships => false;
}

/// <summary>A single line of text.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewTextColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>The largest maximum length.</summary>
    public const int Limit = 4000;

    /// <summary>Gets the maximum length, from 1 to <see cref="Limit"/>. Defaults to 100.</summary>
    public int MaxLength { get; init; } = 100;

    /// <inheritdoc/>
    public override string Kind => "text";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "StringType";
}

/// <summary>Multiple lines of text.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewMemoColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>The largest maximum length.</summary>
    public const int Limit = 1_048_576;

    /// <summary>Gets the maximum length, from 1 to <see cref="Limit"/>. Defaults to 2000.</summary>
    public int MaxLength { get; init; } = 2000;

    /// <inheritdoc/>
    public override string Kind => "memo";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "MemoType";
}

/// <summary>A whole number.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewIntegerColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>Gets the smallest allowed value. Defaults to the smallest 32-bit integer.</summary>
    public int MinValue { get; init; } = int.MinValue;

    /// <summary>Gets the largest allowed value. Defaults to the largest 32-bit integer.</summary>
    public int MaxValue { get; init; } = int.MaxValue;

    /// <inheritdoc/>
    public override string Kind => "integer";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "IntegerType";
}

/// <summary>A decimal number.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewDecimalColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>The largest precision.</summary>
    public const int MaxPrecision = 10;

    /// <summary>The largest absolute value Dataverse allows.</summary>
    public const decimal Limit = 100_000_000_000m;

    /// <summary>Gets the number of decimal places, from 0 to <see cref="MaxPrecision"/>. Defaults to 2.</summary>
    public int Precision { get; init; } = 2;

    /// <summary>Gets the smallest allowed value, not below minus <see cref="Limit"/>. Defaults to minus <see cref="Limit"/>.</summary>
    public decimal MinValue { get; init; } = -Limit;

    /// <summary>Gets the largest allowed value, not above <see cref="Limit"/>. Defaults to <see cref="Limit"/>.</summary>
    public decimal MaxValue { get; init; } = Limit;

    /// <inheritdoc/>
    public override string Kind => "decimal";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "DecimalType";
}

/// <summary>Yes or no.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="TrueLabel">The label of the true option.</param>
/// <param name="FalseLabel">The label of the false option.</param>
public sealed record NewBooleanColumn(string SchemaName, LabelText DisplayName, LabelText TrueLabel, LabelText FalseLabel)
    : NewColumn(SchemaName, DisplayName)
{
    /// <summary>Gets the value of new records. Defaults to <see langword="false"/>.</summary>
    public bool DefaultValue { get; init; }

    /// <inheritdoc/>
    public override string Kind => "boolean";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "BooleanType";
}

/// <summary>A date without time, stored without time zone conversion.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewDateColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <inheritdoc/>
    public override string Kind => "date";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "DateTimeType";
}

/// <summary>A date and time.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewDateTimeColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>
    /// Gets whether the value is stored as entered, without conversion to the user's time zone.
    /// Defaults to <see langword="false"/>: stored in UTC and shown in the user's time zone.
    /// </summary>
    public bool TimeZoneIndependent { get; init; }

    /// <inheritdoc/>
    public override string Kind => "datetime";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "DateTimeType";
}

/// <summary>One option from a list: either local options, or a global choice. Exactly one of the two is given.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewChoiceColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>Gets the labels of local options; values are numbered from the publisher's option value prefix.</summary>
    public IReadOnlyList<LabelText> Options { get; init; } = [];

    /// <summary>Gets the name of the global choice whose options the column uses.</summary>
    public string? GlobalChoice { get; init; }

    /// <inheritdoc/>
    public override string Kind => "choice";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "PicklistType";
}

/// <summary>Any number of options from a list: either local options, or a global choice. Exactly one of the two is given.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewMultiChoiceColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>Gets the labels of local options; values are numbered from the publisher's option value prefix.</summary>
    public IReadOnlyList<LabelText> Options { get; init; } = [];

    /// <summary>Gets the name of the global choice whose options the column uses.</summary>
    public string? GlobalChoice { get; init; }

    /// <inheritdoc/>
    public override string Kind => "multichoice";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "MultiSelectPicklistType";
}

/// <summary>An image.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewImageColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <summary>The largest maximum size in kilobytes.</summary>
    public const int Limit = 30720;

    /// <summary>Gets the maximum size in kilobytes, from 1 to <see cref="Limit"/>. Defaults to 10240.</summary>
    public int MaxSizeInKb { get; init; } = 10240;

    /// <summary>Gets whether the full image is stored in addition to the thumbnail.</summary>
    public bool CanStoreFullImage { get; init; }

    /// <inheritdoc/>
    public override string Kind => "image";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "ImageType";
}

/// <summary>A reference to a record of one other table, created with a one-to-many relationship.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="TargetTable">The logical name of the referenced table.</param>
public sealed record NewLookupColumn(string SchemaName, LabelText DisplayName, string TargetTable) : NewColumn(SchemaName, DisplayName)
{
    /// <inheritdoc/>
    public override string Kind => "lookup";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "LookupType";

    /// <inheritdoc/>
    internal override bool HasRelationships => true;
}

/// <summary>A reference to an account or a contact.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
public sealed record NewCustomerColumn(string SchemaName, LabelText DisplayName) : NewColumn(SchemaName, DisplayName)
{
    /// <inheritdoc/>
    public override string Kind => "customer";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "CustomerType";

    /// <inheritdoc/>
    internal override bool HasRelationships => true;
}

/// <summary>A reference to a record of one of several tables.</summary>
/// <param name="SchemaName">The schema name.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="TargetTables">The logical names of the referenced tables, at least two.</param>
public sealed record NewPolymorphicColumn(string SchemaName, LabelText DisplayName, IReadOnlyList<string> TargetTables)
    : NewColumn(SchemaName, DisplayName)
{
    /// <inheritdoc/>
    public override string Kind => "polymorphic";

    /// <inheritdoc/>
    internal override string AttributeTypeName => "LookupType";

    /// <inheritdoc/>
    internal override bool HasRelationships => true;
}
