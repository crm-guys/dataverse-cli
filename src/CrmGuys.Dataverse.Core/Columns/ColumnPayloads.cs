using System.Globalization;
using CrmGuys.Dataverse.Core.Choices;
using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>Checks new columns and writes them in the shape of the Web API's attribute metadata.</summary>
internal static class ColumnPayloads
{
    private const string Crm = "Microsoft.Dynamics.CRM.";

    /// <summary>Checks the values of a column that need no request: schema name, ranges and labels.</summary>
    /// <param name="column">The column.</param>
    /// <param name="context">The context that gives the prefix and languages.</param>
    /// <exception cref="InputException">A value breaks the rules.</exception>
    internal static void Validate(NewColumn column, SchemaContext context)
    {
        SchemaNames.Validate(column.SchemaName, context.Prefix, "column");
        context.Label(column.DisplayName, "display name");
        if (column.Description is not null)
        {
            context.Label(column.Description, "description");
        }

        switch (column)
        {
            case NewTextColumn text:
                Range(text.MaxLength, 1, NewTextColumn.Limit, "maximum length");
                break;
            case NewMemoColumn memo:
                Range(memo.MaxLength, 1, NewMemoColumn.Limit, "maximum length");
                break;
            case NewIntegerColumn integer when integer.MinValue > integer.MaxValue:
                throw new InputException($"The minimum {integer.MinValue} is larger than the maximum {integer.MaxValue}.");
            case NewDecimalColumn number:
                Range(number.Precision, 0, NewDecimalColumn.MaxPrecision, "precision");
                if (number.MinValue < -NewDecimalColumn.Limit || number.MaxValue > NewDecimalColumn.Limit || number.MinValue > number.MaxValue)
                {
                    throw new InputException(string.Create(
                        CultureInfo.InvariantCulture,
                        $"The minimum and maximum must lie from {-NewDecimalColumn.Limit} to {NewDecimalColumn.Limit}, with the minimum not above the maximum."));
                }

                break;
            case NewBooleanColumn boolean:
                context.Label(boolean.TrueLabel, "true label");
                context.Label(boolean.FalseLabel, "false label");
                break;
            case NewChoiceColumn choice:
                OptionsOrGlobal(choice.Options.Count, choice.GlobalChoice);
                if (choice.GlobalChoice is null)
                {
                    ChoiceOptions.ToMetadata(choice.Options, context);
                }

                break;
            case NewMultiChoiceColumn choice:
                OptionsOrGlobal(choice.Options.Count, choice.GlobalChoice);
                if (choice.GlobalChoice is null)
                {
                    ChoiceOptions.ToMetadata(choice.Options, context);
                }

                break;
            case NewImageColumn image:
                Range(image.MaxSizeInKb, 1, NewImageColumn.Limit, "maximum size in KB");
                break;
            case NewLookupColumn lookup:
                ArgumentException.ThrowIfNullOrWhiteSpace(lookup.TargetTable);
                break;
            case NewPolymorphicColumn polymorphic:
                if (polymorphic.TargetTables.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
                {
                    throw new InputException("A polymorphic lookup needs at least two different target tables.");
                }

                break;
        }
    }

    /// <summary>Gets the attribute metadata of a column that is created on its own, without relationships.</summary>
    /// <param name="column">The column.</param>
    /// <param name="context">The context that gives the option value prefix and languages.</param>
    /// <param name="globalChoiceId">The metadata ID of the global choice of a choice column that uses one.</param>
    /// <returns>The attribute metadata.</returns>
    internal static Dictionary<string, object?> Attribute(NewColumn column, SchemaContext context, Guid? globalChoiceId)
    {
        switch (column)
        {
            case NewTextColumn text:
                var textPayload = Common(column, context, "StringAttributeMetadata");
                textPayload["AttributeType"] = "String";
                textPayload["MaxLength"] = text.MaxLength;
                textPayload["FormatName"] = new Dictionary<string, object?> { ["Value"] = "Text" };
                return textPayload;
            case NewMemoColumn memo:
                var memoPayload = Common(column, context, "MemoAttributeMetadata");
                memoPayload["AttributeType"] = "Memo";
                memoPayload["Format"] = "TextArea";
                memoPayload["MaxLength"] = memo.MaxLength;
                return memoPayload;
            case NewIntegerColumn integer:
                var integerPayload = Common(column, context, "IntegerAttributeMetadata");
                integerPayload["AttributeType"] = "Integer";
                integerPayload["Format"] = "None";
                integerPayload["MinValue"] = integer.MinValue;
                integerPayload["MaxValue"] = integer.MaxValue;
                return integerPayload;
            case NewDecimalColumn number:
                var decimalPayload = Common(column, context, "DecimalAttributeMetadata");
                decimalPayload["AttributeType"] = "Decimal";
                decimalPayload["Precision"] = number.Precision;
                decimalPayload["MinValue"] = number.MinValue;
                decimalPayload["MaxValue"] = number.MaxValue;
                return decimalPayload;
            case NewBooleanColumn boolean:
                var booleanPayload = Common(column, context, "BooleanAttributeMetadata");
                booleanPayload["AttributeType"] = "Boolean";
                booleanPayload["DefaultValue"] = boolean.DefaultValue;
                booleanPayload["OptionSet"] = new Dictionary<string, object?>
                {
                    ["@odata.type"] = Crm + "BooleanOptionSetMetadata",
                    ["OptionSetType"] = "Boolean",
                    ["TrueOption"] = new Dictionary<string, object?> { ["Value"] = 1, ["Label"] = context.Label(boolean.TrueLabel, "true label") },
                    ["FalseOption"] = new Dictionary<string, object?> { ["Value"] = 0, ["Label"] = context.Label(boolean.FalseLabel, "false label") },
                };
                return booleanPayload;
            case NewDateColumn:
                var datePayload = Common(column, context, "DateTimeAttributeMetadata");
                datePayload["AttributeType"] = "DateTime";
                datePayload["Format"] = "DateOnly";
                datePayload["DateTimeBehavior"] = new Dictionary<string, object?> { ["Value"] = "DateOnly" };
                return datePayload;
            case NewDateTimeColumn dateTime:
                var dateTimePayload = Common(column, context, "DateTimeAttributeMetadata");
                dateTimePayload["AttributeType"] = "DateTime";
                dateTimePayload["Format"] = "DateAndTime";
                dateTimePayload["DateTimeBehavior"] = new Dictionary<string, object?>
                {
                    ["Value"] = dateTime.TimeZoneIndependent ? "TimeZoneIndependent" : "UserLocal",
                };
                return dateTimePayload;
            case NewChoiceColumn choice:
                var choicePayload = Common(column, context, "PicklistAttributeMetadata");
                choicePayload["AttributeType"] = "Picklist";
                Options(choicePayload, choice.Options, globalChoiceId, context);
                return choicePayload;
            case NewMultiChoiceColumn choice:
                var multiPayload = Common(column, context, "MultiSelectPicklistAttributeMetadata");
                multiPayload["AttributeType"] = "Virtual";
                multiPayload["AttributeTypeName"] = new Dictionary<string, object?> { ["Value"] = "MultiSelectPicklistType" };
                Options(multiPayload, choice.Options, globalChoiceId, context);
                return multiPayload;
            case NewImageColumn image:
                var imagePayload = Common(column, context, "ImageAttributeMetadata");
                imagePayload["AttributeType"] = "Virtual";
                imagePayload["AttributeTypeName"] = new Dictionary<string, object?> { ["Value"] = "ImageType" };
                imagePayload["MaxSizeInKB"] = image.MaxSizeInKb;
                imagePayload["CanStoreFullImage"] = image.CanStoreFullImage;
                return imagePayload;
            default:
                throw new ArgumentException($"A {column.Kind} column is created with relationships, not on its own.", nameof(column));
        }
    }

    /// <summary>Gets the one-to-many relationship that creates a lookup column.</summary>
    /// <param name="column">The lookup column.</param>
    /// <param name="table">The logical name of the table that gets the column.</param>
    /// <param name="targetPrimaryId">The primary key column of the referenced table.</param>
    /// <param name="context">The context that gives the languages.</param>
    /// <returns>The relationship metadata with its lookup.</returns>
    internal static Dictionary<string, object?> LookupRelationship(NewLookupColumn column, string table, string targetPrimaryId, SchemaContext context)
    {
        var relationship = Relationship($"{column.SchemaName}_{table}", column.TargetTable, table, targetPrimaryId);
        relationship["@odata.type"] = Crm + "OneToManyRelationshipMetadata";
        var lookup = Common(column, context, "LookupAttributeMetadata");
        lookup["AttributeType"] = "Lookup";
        lookup["AttributeTypeName"] = new Dictionary<string, object?> { ["Value"] = "LookupType" };
        relationship["Lookup"] = lookup;
        return relationship;
    }

    /// <summary>Gets the parameters of the action that creates a lookup to several tables: <c>CreateCustomerRelationships</c> or <c>CreatePolymorphicLookupAttribute</c>.</summary>
    /// <param name="column">The customer or polymorphic column.</param>
    /// <param name="table">The logical name of the table that gets the column.</param>
    /// <param name="targets">The referenced tables with their primary key column.</param>
    /// <param name="context">The context that gives the solution and languages.</param>
    /// <returns>The action parameters.</returns>
    internal static Dictionary<string, object?> MultiTableLookup(
        NewColumn column,
        string table,
        IReadOnlyList<(string Table, string PrimaryId)> targets,
        SchemaContext context)
    {
        var lookup = Common(column, context, "ComplexLookupAttributeMetadata");
        lookup["AttributeType"] = column is NewCustomerColumn ? "Customer" : "Lookup";
        lookup["AttributeTypeName"] = new Dictionary<string, object?> { ["Value"] = column.AttributeTypeName };
        return new Dictionary<string, object?>
        {
            ["OneToManyRelationships"] = targets
                .Select(t => Relationship($"{column.SchemaName}_{table}_{t.Table}", t.Table, table, t.PrimaryId))
                .ToList(),
            ["Lookup"] = lookup,
            ["SolutionUniqueName"] = context.Solution.UniqueName,
        };
    }

    private static Dictionary<string, object?> Common(NewColumn column, SchemaContext context, string type)
    {
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = Crm + type,
            ["SchemaName"] = column.SchemaName,
            ["DisplayName"] = context.Label(column.DisplayName, "display name"),
            ["RequiredLevel"] = RequiredLevels.ToMetadata(column.RequiredLevel),
        };
        if (column.Description is not null)
        {
            payload["Description"] = context.Label(column.Description, "description");
        }

        return payload;
    }

    private static Dictionary<string, object?> Relationship(string schemaName, string referenced, string referencing, string referencedAttribute) => new()
    {
        ["SchemaName"] = schemaName,
        ["ReferencedEntity"] = referenced,
        ["ReferencedAttribute"] = referencedAttribute,
        ["ReferencingEntity"] = referencing,
        ["AssociatedMenuConfiguration"] = new Dictionary<string, object?>
        {
            ["Behavior"] = "UseCollectionName",
            ["Group"] = "Details",
            ["Order"] = 10000,
        },
        ["CascadeConfiguration"] = new Dictionary<string, object?>
        {
            ["Assign"] = "NoCascade",
            ["Delete"] = "RemoveLink",
            ["Merge"] = "NoCascade",
            ["Reparent"] = "NoCascade",
            ["Share"] = "NoCascade",
            ["Unshare"] = "NoCascade",
        },
    };

    private static void Options(
        Dictionary<string, object?> payload,
        IReadOnlyList<Labels.LabelText> options,
        Guid? globalChoiceId,
        SchemaContext context)
    {
        if (globalChoiceId is { } id)
        {
            payload["GlobalOptionSet@odata.bind"] = $"/GlobalOptionSetDefinitions({id})";
            return;
        }

        payload["OptionSet"] = new Dictionary<string, object?>
        {
            ["@odata.type"] = Crm + "OptionSetMetadata",
            ["IsGlobal"] = false,
            ["OptionSetType"] = "Picklist",
            ["Options"] = ChoiceOptions.ToMetadata(options, context),
        };
    }

    private static void OptionsOrGlobal(int options, string? globalChoice)
    {
        if ((options == 0) == string.IsNullOrWhiteSpace(globalChoice))
        {
            throw new InputException("Give either options or a global choice for the column, not both and not neither.");
        }
    }

    private static void Range(int value, int min, int max, string what)
    {
        if (value < min || value > max)
        {
            throw new InputException(string.Create(CultureInfo.InvariantCulture, $"The {what} must be from {min} to {max}, not {value}."));
        }
    }
}
