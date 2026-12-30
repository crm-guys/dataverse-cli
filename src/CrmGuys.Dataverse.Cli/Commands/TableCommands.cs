using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Tables;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv table</c> commands.</summary>
internal static class TableCommands
{
    /// <summary>Creates <c>dv table</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("table", "Create and delete tables, and show their columns.")
        {
            CreateCommand(globals, services),
            Delete(globals, services),
            Metadata(globals, services),
        };

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var schemaName = SchemaOptions.SchemaName("table");
        var displayName = SchemaOptions.Label("--display-name", "The display name.", required: true);
        var pluralName = SchemaOptions.Label("--plural-name", "The plural display name.", required: true);
        var description = SchemaOptions.Label("--description", "The description.", required: false);
        var primaryDisplayName = SchemaOptions.Label("--primary-column-display-name", "The display name of the primary name column.", required: true);
        var primarySchemaName = new Option<string?>("--primary-column-schema-name")
        {
            Description = "The schema name of the primary name column. Defaults to the table's schema name followed by 'name'.",
            HelpName = "name",
        };
        var primaryMaxLength = new Option<int>("--primary-column-max-length")
        {
            Description = $"The maximum length of the primary name column, 1 to {NewTable.MaxPrimaryColumnLength}. Defaults to 100.",
            HelpName = "length",
            DefaultValueFactory = _ => 100,
        };
        var ownership = new Option<string>("--ownership")
        {
            Description = "Who owns the records: user (users and teams) or organization. Defaults to user.",
            HelpName = "user|organization",
            DefaultValueFactory = _ => "user",
        };
        ownership.AcceptOnlyFromAmong("user", "organization");
        var hasNotes = new Option<bool>("--has-notes") { Description = "Allow notes and attachments on records." };
        var hasActivities = new Option<bool>("--has-activities") { Description = "Allow activities on records." };
        var solution = SchemaOptions.Solution();
        var language = LanguageOptions.CommandLanguage();
        var command = new Command("create", "Create a custom table with its primary name column. An existing table is left unchanged.")
        {
            schemaName, displayName, pluralName, description, primaryDisplayName, primarySchemaName, primaryMaxLength,
            ownership, hasNotes, hasActivities, solution, language,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var result = context.ParseResult;
            var table = new NewTable(
                result.GetRequiredValue(schemaName),
                result.GetValue(displayName)!,
                result.GetValue(pluralName)!,
                result.GetValue(primaryDisplayName)!)
            {
                Description = result.GetValue(description),
                PrimaryColumnSchemaName = result.GetValue(primarySchemaName),
                PrimaryColumnMaxLength = result.GetValue(primaryMaxLength),
                Ownership = result.GetValue(ownership) == "organization" ? TableOwnership.Organization : TableOwnership.User,
                HasNotes = result.GetValue(hasNotes),
                HasActivities = result.GetValue(hasActivities),
            };
            var target = context.RequireTarget();
            var client = context.ConnectForChanges(target);
            var schema = await context.LoadSchemaContextAsync(target, client, solution, language, cancellationToken).ConfigureAwait(false);
            var change = await new TableService(client).CreateAsync(table, schema, cancellationToken).ConfigureAwait(false);

            context.WriteResult(
                new { table = change.Component, change.Created, change.AddedToSolution, change.Solution },
                output => output.WriteLine(SchemaOptions.Describe(change, $"table '{change.Component.LogicalName}'")));
        });
        return command;
    }

    private static Command Delete(GlobalOptions globals, IServiceProvider services)
    {
        var table = new Argument<string>("table") { Description = "The logical name of the custom table." };
        var yes = new Option<bool>("--yes", "-y")
        {
            Description = "Delete without asking. Required where nobody can answer the question, such as in a pipeline.",
        };
        var command = new Command(
            "delete",
            "Delete a custom table with all its records. A table that does not exist is not an error.")
        {
            table, yes,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var logicalName = context.ParseResult.GetRequiredValue(table);
            var client = context.ConnectForChanges(context.RequireTarget());
            if (!context.ParseResult.GetValue(yes))
            {
                var prompter = context.Get<IPrompter>();
                if (!prompter.CanPrompt)
                {
                    throw new InputException($"Deleting table '{logicalName}' deletes all its records: pass --yes to confirm.");
                }

                if (!prompter.Confirm($"Delete table '{logicalName}' and all its records?", defaultValue: false))
                {
                    throw new InputException($"Did not delete table '{logicalName}'.");
                }
            }

            var deleted = await new TableService(client).DeleteAsync(logicalName, cancellationToken).ConfigureAwait(false);

            context.WriteResult(
                new { table = deleted?.LogicalName ?? logicalName.ToLowerInvariant(), deleted = deleted is not null },
                output => output.WriteLine(deleted is null
                    ? $"Table '{logicalName}' does not exist; nothing to delete."
                    : $"Deleted table '{deleted.LogicalName}'."));
        });
        return command;
    }

    private static Command Metadata(GlobalOptions globals, IServiceProvider services)
    {
        var table = new Argument<string>("table") { Description = "The logical name of the table, such as account or cts_project." };
        var column = new Option<string[]>("--column")
        {
            Description = "Show only this column, with its description and its flags. Repeat for more columns.",
            HelpName = "logical-name",
            Arity = ArgumentArity.ZeroOrMore,
            AllowMultipleArgumentsPerToken = false,
        };
        var allLanguages = new Option<bool>("--all-languages")
        {
            Description = "Add the labels and descriptions in every language: displayNames, pluralNames and descriptions with --json, every language with --column.",
        };
        var command = new Command("metadata", "Show a table and its columns.") { table, column, allLanguages };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var columnNames = context.ParseResult.GetValue(column) ?? [];
            var everyLanguage = context.ParseResult.GetValue(allLanguages);
            var client = context.Connect(context.RequireTarget());
            var metadata = await new TableService(client)
                .GetMetadataAsync(context.ParseResult.GetRequiredValue(table), columnNames, everyLanguage, cancellationToken)
                .ConfigureAwait(false);

            context.WriteResult(new { table = metadata }, output =>
            {
                output.WriteLine($"Table:        {metadata.LogicalName} ({metadata.DisplayName ?? metadata.SchemaName})");
                output.WriteLine($"Entity set:   {metadata.EntitySetName}");
                output.WriteLine($"Primary key:  {metadata.PrimaryIdAttribute}");
                output.WriteLine($"Primary name: {metadata.PrimaryNameAttribute ?? "(none)"}");
                output.WriteLine($"Ownership:    {metadata.Ownership}");
                if (columnNames.Length > 0)
                {
                    foreach (var c in metadata.Columns)
                    {
                        output.WriteLine();
                        WriteColumn(output, c, everyLanguage);
                    }

                    return;
                }

                output.WriteLine();
                var columns = new TextTable("COLUMN", "TYPE", "REQUIRED", "CREATE", "UPDATE", "CUSTOM", "PART OF", "DISPLAY NAME");
                foreach (var c in metadata.Columns)
                {
                    columns.Add(
                        c.LogicalName, c.Type, c.RequiredLevel, YesNo(c.IsValidForCreate), YesNo(c.IsValidForUpdate), YesNo(c.IsCustom), c.AttributeOf, c.DisplayName);
                }

                columns.Write(output);
            });
        });
        return command;
    }

    private static void WriteColumn(TextWriter output, ColumnMetadata column, bool everyLanguage)
    {
        output.WriteLine($"Column:       {column.LogicalName}");
        output.WriteLine($"Schema name:  {column.SchemaName}");
        output.WriteLine($"Type:         {column.Type}");
        if (everyLanguage)
        {
            WriteTexts(output, "Display name:", column.DisplayNames);
            WriteTexts(output, "Description:", column.Descriptions);
        }
        else
        {
            output.WriteLine($"Display name: {column.DisplayName ?? "(none)"}");
            output.WriteLine($"Description:  {column.Description ?? "(none)"}");
        }

        output.WriteLine($"Required:     {column.RequiredLevel}");
        output.WriteLine($"Create:       {YesNo(column.IsValidForCreate)}");
        output.WriteLine($"Update:       {YesNo(column.IsValidForUpdate)}");
        output.WriteLine($"Part of:      {column.AttributeOf ?? "(none)"}");
        output.WriteLine($"Custom:       {YesNo(column.IsCustom)}");
        output.WriteLine($"Managed:      {YesNo(column.IsManaged)}");
        output.WriteLine($"Customizable: {YesNo(column.IsCustomizable)}");
        output.WriteLine($"Renameable:   {YesNo(column.IsRenameable)}");
    }

    private static void WriteTexts(TextWriter output, string heading, IReadOnlyDictionary<int, string>? texts)
    {
        if (texts is null || texts.Count == 0)
        {
            output.WriteLine($"{heading,-13} (none)");
            return;
        }

        var first = true;
        foreach (var (language, text) in texts)
        {
            output.WriteLine($"{(first ? heading : string.Empty),-13} {language}  {text}");
            first = false;
        }
    }

    private static string YesNo(bool value) => value ? "yes" : "no";
}
