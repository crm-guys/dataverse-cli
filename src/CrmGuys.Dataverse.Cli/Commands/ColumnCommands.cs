using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Columns;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv column</c> commands.</summary>
internal static class ColumnCommands
{
    /// <summary>Creates <c>dv column</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services)
    {
        var add = new Command("add", "Add a column to a table. A column that exists already with the same type is left unchanged.");
        foreach (var kind in Kinds())
        {
            add.Subcommands.Add(kind(globals, services));
        }

        return new Command("column", "Add columns to tables and change the labels of existing columns.") { add, Update(globals, services) };
    }

    private static Command Update(GlobalOptions globals, IServiceProvider services)
    {
        var table = new Option<string>("--table") { Description = "The logical name of the table the column belongs to.", HelpName = "table", Required = true };
        var column = new Option<string>("--column") { Description = "The logical name of the column, such as createdon.", HelpName = "logical-name", Required = true };
        var displayName = SchemaOptions.Label(
            "--display-name", "The new display name. Only the languages given change; the others keep their text.", required: false);
        var description = SchemaOptions.Label(
            "--description", "The new description. Only the languages given change; the others keep their text.", required: false);
        var solution = new Option<string?>("--solution")
        {
            Description = "The unmanaged solution to add the column to, with its table as a shell. Defaults to the profile's solution.",
            HelpName = "unique-name",
        };
        var language = LanguageOptions.CommandLanguage();
        var command = new Command(
            "update",
            "Change the display name or description of an existing column, also a system column, and add the column to an unmanaged solution. "
                + "Publish the table afterwards so that apps show the change.")
        {
            table, column, displayName, description, solution, language,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var newDisplayName = context.ParseResult.GetValue(displayName);
            var newDescription = context.ParseResult.GetValue(description);
            if (newDisplayName is null && newDescription is null)
            {
                throw new InputException("Name a label to change: --display-name, --description or both.");
            }

            var target = context.RequireTarget();
            var client = context.ConnectForChanges(target);
            var schema = await context.LoadSchemaContextAsync(target, client, solution, language, cancellationToken).ConfigureAwait(false);
            var change = await new ColumnService(client).UpdateLabelsAsync(
                context.ParseResult.GetRequiredValue(table),
                context.ParseResult.GetRequiredValue(column),
                newDisplayName,
                newDescription,
                schema,
                cancellationToken).ConfigureAwait(false);

            context.WriteResult(change, output => WriteLabelChange(output, change));
        });
        return command;
    }

    private static void WriteLabelChange(TextWriter output, ColumnLabelChange change)
    {
        var what = $"column '{change.Column}' on table '{change.Table}'";
        if (change.Changed)
        {
            var labels = new[] { ("display name", change.DisplayName), ("description", change.Description) }
                .Where(l => l.Item2 is not null)
                .Select(l => $"{l.Item1} ({string.Join(", ", l.Item2!.Keys)})");
            output.WriteLine($"Changed the {string.Join(" and ", labels)} of {what}.");
        }
        else
        {
            output.WriteLine($"The labels of {what} have these texts already; left them unchanged.");
        }

        if (change.TableAddedToSolution)
        {
            output.WriteLine($"Added table '{change.Table}' to solution '{change.Solution}' as a shell, without its columns, forms, views or properties.");
        }

        if (change.AddedToSolution)
        {
            output.WriteLine($"Added {what} to solution '{change.Solution}'.");
        }

        if (change.Changed)
        {
            output.WriteLine($"Apps show the new labels once the table is published: dv publish --table {change.Table}");
        }
    }

    private static IEnumerable<Func<GlobalOptions, IServiceProvider, Command>> Kinds() =>
    [
        Text, Memo, Integer, Decimal, Boolean, Date, DateTime, Choice, MultiChoice, Lookup, Customer, Polymorphic, Image,
    ];

    private static Command Text(GlobalOptions globals, IServiceProvider services)
    {
        var maxLength = new Option<int>("--max-length")
        {
            Description = $"The maximum length, 1 to {NewTextColumn.Limit}. Defaults to 100.",
            HelpName = "length",
            DefaultValueFactory = _ => 100,
        };
        return Kind("text", "Add a single line of text.", globals, services, [maxLength], (result, c) =>
            new NewTextColumn(c.SchemaName(result), c.DisplayName(result)) { MaxLength = result.GetValue(maxLength) });
    }

    private static Command Memo(GlobalOptions globals, IServiceProvider services)
    {
        var maxLength = new Option<int>("--max-length")
        {
            Description = $"The maximum length, 1 to {NewMemoColumn.Limit}. Defaults to 2000.",
            HelpName = "length",
            DefaultValueFactory = _ => 2000,
        };
        return Kind("memo", "Add multiple lines of text.", globals, services, [maxLength], (result, c) =>
            new NewMemoColumn(c.SchemaName(result), c.DisplayName(result)) { MaxLength = result.GetValue(maxLength) });
    }

    private static Command Integer(GlobalOptions globals, IServiceProvider services)
    {
        var min = new Option<int?>("--min") { Description = "The smallest allowed value. Defaults to the smallest 32-bit integer.", HelpName = "value" };
        var max = new Option<int?>("--max") { Description = "The largest allowed value. Defaults to the largest 32-bit integer.", HelpName = "value" };
        return Kind("integer", "Add a whole number.", globals, services, [min, max], (result, c) =>
            new NewIntegerColumn(c.SchemaName(result), c.DisplayName(result))
            {
                MinValue = result.GetValue(min) ?? int.MinValue,
                MaxValue = result.GetValue(max) ?? int.MaxValue,
            });
    }

    private static Command Decimal(GlobalOptions globals, IServiceProvider services)
    {
        var precision = new Option<int>("--precision")
        {
            Description = $"The number of decimal places, 0 to {NewDecimalColumn.MaxPrecision}. Defaults to 2.",
            HelpName = "digits",
            DefaultValueFactory = _ => 2,
        };
        var min = new Option<decimal?>("--min") { Description = "The smallest allowed value. Defaults to -100000000000.", HelpName = "value" };
        var max = new Option<decimal?>("--max") { Description = "The largest allowed value. Defaults to 100000000000.", HelpName = "value" };
        return Kind("decimal", "Add a decimal number.", globals, services, [precision, min, max], (result, c) =>
            new NewDecimalColumn(c.SchemaName(result), c.DisplayName(result))
            {
                Precision = result.GetValue(precision),
                MinValue = result.GetValue(min) ?? -NewDecimalColumn.Limit,
                MaxValue = result.GetValue(max) ?? NewDecimalColumn.Limit,
            });
    }

    private static Command Boolean(GlobalOptions globals, IServiceProvider services)
    {
        var trueLabel = SchemaOptions.Label("--true-label", "The label of the true option.", required: true);
        var falseLabel = SchemaOptions.Label("--false-label", "The label of the false option.", required: true);
        var defaultValue = new Option<bool>("--default-true") { Description = "Make true the value of new records; otherwise it is false." };
        return Kind("boolean", "Add a yes/no column.", globals, services, [trueLabel, falseLabel, defaultValue], (result, c) =>
            new NewBooleanColumn(c.SchemaName(result), c.DisplayName(result), result.GetValue(trueLabel)!, result.GetValue(falseLabel)!)
            {
                DefaultValue = result.GetValue(defaultValue),
            });
    }

    private static Command Date(GlobalOptions globals, IServiceProvider services) =>
        Kind("date", "Add a date without time, stored without time zone conversion.", globals, services, [], (result, c) =>
            new NewDateColumn(c.SchemaName(result), c.DisplayName(result)));

    private static Command DateTime(GlobalOptions globals, IServiceProvider services)
    {
        var independent = new Option<bool>("--time-zone-independent")
        {
            Description = "Store the value as entered, without converting it to the user's time zone.",
        };
        return Kind("datetime", "Add a date and time.", globals, services, [independent], (result, c) =>
            new NewDateTimeColumn(c.SchemaName(result), c.DisplayName(result)) { TimeZoneIndependent = result.GetValue(independent) });
    }

    private static Command Choice(GlobalOptions globals, IServiceProvider services)
    {
        var options = SchemaOptions.ChoiceOptions(required: false);
        var global = GlobalChoice();
        return Kind("choice", "Add a choice of one option, from its own options or a global choice.", globals, services, [options, global], (result, c) =>
            new NewChoiceColumn(c.SchemaName(result), c.DisplayName(result)) { Options = result.GetValue(options) ?? [], GlobalChoice = result.GetValue(global) });
    }

    private static Command MultiChoice(GlobalOptions globals, IServiceProvider services)
    {
        var options = SchemaOptions.ChoiceOptions(required: false);
        var global = GlobalChoice();
        return Kind("multichoice", "Add a choice of any number of options, from its own options or a global choice.", globals, services, [options, global], (result, c) =>
            new NewMultiChoiceColumn(c.SchemaName(result), c.DisplayName(result)) { Options = result.GetValue(options) ?? [], GlobalChoice = result.GetValue(global) });
    }

    private static Command Lookup(GlobalOptions globals, IServiceProvider services)
    {
        var target = new Option<string>("--target")
        {
            Description = "The logical name of the referenced table, such as account.",
            HelpName = "table",
            Required = true,
        };
        return Kind("lookup", "Add a reference to a record of another table, with its relationship.", globals, services, [target], (result, c) =>
            new NewLookupColumn(c.SchemaName(result), c.DisplayName(result), result.GetRequiredValue(target)));
    }

    private static Command Customer(GlobalOptions globals, IServiceProvider services) =>
        Kind("customer", "Add a reference to an account or a contact.", globals, services, [], (result, c) =>
            new NewCustomerColumn(c.SchemaName(result), c.DisplayName(result)));

    private static Command Polymorphic(GlobalOptions globals, IServiceProvider services)
    {
        var targets = new Option<List<string>>("--target")
        {
            Description = "The logical name of a referenced table; repeat for each table, at least two.",
            HelpName = "table",
            Required = true,
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = false,
        };
        return Kind("polymorphic", "Add a reference to a record of one of several tables.", globals, services, [targets], (result, c) =>
            new NewPolymorphicColumn(c.SchemaName(result), c.DisplayName(result), result.GetRequiredValue(targets)));
    }

    private static Command Image(GlobalOptions globals, IServiceProvider services)
    {
        var maxSize = new Option<int>("--max-size-kb")
        {
            Description = $"The maximum size in KB, 1 to {NewImageColumn.Limit}. Defaults to 10240.",
            HelpName = "kb",
            DefaultValueFactory = _ => 10240,
        };
        var fullImage = new Option<bool>("--store-full-image") { Description = "Store the full image in addition to the thumbnail." };
        return Kind("image", "Add an image.", globals, services, [maxSize, fullImage], (result, c) =>
            new NewImageColumn(c.SchemaName(result), c.DisplayName(result))
            {
                MaxSizeInKb = result.GetValue(maxSize),
                CanStoreFullImage = result.GetValue(fullImage),
            });
    }

    private static Option<string?> GlobalChoice() => new("--global-choice")
    {
        Description = "The name of a global choice whose options the column uses, instead of --option.",
        HelpName = "name",
    };

    private static Command Kind(
        string name,
        string description,
        GlobalOptions globals,
        IServiceProvider services,
        Option[] options,
        Func<ParseResult, CommonOptions, NewColumn> build)
    {
        var common = new CommonOptions();
        var command = new Command(name, description);
        common.AddTo(command);
        foreach (var option in options)
        {
            command.Options.Add(option);
        }

        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var column = build(context.ParseResult, common) with
            {
                Description = context.ParseResult.GetValue(common.Description),
                RequiredLevel = context.ParseResult.GetValue(common.Required),
            };
            var target = context.RequireTarget();
            var client = context.ConnectForChanges(target);
            var schema = await context.LoadSchemaContextAsync(target, client, common.Solution, common.Language, cancellationToken).ConfigureAwait(false);
            var change = await new ColumnService(client)
                .AddAsync(context.ParseResult.GetRequiredValue(common.Table), column, schema, cancellationToken).ConfigureAwait(false);

            context.WriteResult(
                new { column = change.Component, change.Created, change.AddedToSolution, change.TablesAddedToSolution, change.Solution },
                output =>
                {
                    foreach (var shell in change.TablesAddedToSolution)
                    {
                        output.WriteLine($"Added table '{shell}' to solution '{change.Solution}' as a shell, without its columns, forms, views or properties.");
                    }

                    output.WriteLine(SchemaOptions.Describe(
                        change,
                        $"{change.Component.Kind} column '{change.Component.LogicalName}' on table '{change.Component.Table}'"));
                });
        });
        return command;
    }

    /// <summary>The options every <c>dv column add</c> command has.</summary>
    private sealed class CommonOptions
    {
        public Option<string> Table { get; } = new("--table")
        {
            Description = "The logical name of the table that gets the column.",
            HelpName = "table",
            Required = true,
        };

        public Option<string> Schema { get; } = SchemaOptions.SchemaName("column");

        public Option<LabelText?> Display { get; } = SchemaOptions.Label("--display-name", "The display name.", required: true);

        public Option<LabelText?> Description { get; } = SchemaOptions.Label("--description", "The description.", required: false);

        public Option<RequiredLevel> Required { get; } = SchemaOptions.RequiredLevel();

        public Option<string?> Solution { get; } = SchemaOptions.Solution();

        public Option<int?> Language { get; } = LanguageOptions.CommandLanguage();

        public string SchemaName(ParseResult result) => result.GetRequiredValue(Schema);

        public LabelText DisplayName(ParseResult result) => result.GetValue(Display)!;

        public void AddTo(Command command)
        {
            command.Options.Add(Table);
            command.Options.Add(Schema);
            command.Options.Add(Display);
            command.Options.Add(Description);
            command.Options.Add(Required);
            command.Options.Add(Solution);
            command.Options.Add(Language);
        }
    }
}
