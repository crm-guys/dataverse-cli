using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Records;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv record</c> commands.</summary>
internal static class RecordCommands
{
    private const string FormattedValueSuffix = "@OData.Community.Display.V1.FormattedValue";

    /// <summary>Creates <c>dv record</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("record", "Query, create and update records.")
        {
            Query(globals, services),
            CreateCommand(globals, services),
            Update(globals, services),
        };

    private static Command Query(GlobalOptions globals, IServiceProvider services)
    {
        var table = new Option<string?>("--table") { Description = "The logical name of the table to query with OData, such as account.", HelpName = "table" };
        var select = new Option<string?>("--select") { Description = "The columns to return, separated by commas. Defaults to all columns.", HelpName = "columns" };
        var filter = new Option<string?>("--filter") { Description = "An OData filter, such as \"statecode eq 0\".", HelpName = "expression" };
        var orderBy = new Option<string?>("--orderby") { Description = "An OData order, such as \"createdon desc\".", HelpName = "expression" };
        var expand = new Option<string?>("--expand") { Description = "An OData expand expression for related records.", HelpName = "expression" };
        var top = new Option<int?>("--top") { Description = "The most records to return. Defaults to all records.", HelpName = "count" };
        var fetchXml = new Option<string?>("--fetchxml")
        {
            Description = "A FetchXML query, or the path of a file that holds one, instead of --table. Pages are read with the paging cookie unless the query sets top or page.",
            HelpName = "query|file",
        };
        var formatted = new Option<bool>("--formatted-values")
        {
            Description = "Add formatted values, such as choice labels, as '<column>@OData.Community.Display.V1.FormattedValue' annotations.",
        };
        var unpublished = new Option<bool>("--unpublished")
        {
            Description = $"Read the unpublished versions, drafts included, of {string.Join(", ", DraftService.TableNames)} records. OData only.",
        };
        var command = new Command("query", "Query records with OData (--table) or FetchXML (--fetchxml), reading every page.")
        {
            table, select, filter, orderBy, expand, top, fetchXml, formatted, unpublished,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var result = context.ParseResult;
            var fetch = result.GetValue(fetchXml);
            var tableName = result.GetValue(table);
            if ((fetch is null) == (tableName is null))
            {
                throw new InputException("Pass either --table for an OData query or --fetchxml for a FetchXML query.");
            }

            object?[] odataValues = [result.GetValue(select), result.GetValue(filter), result.GetValue(orderBy), result.GetValue(expand), result.GetValue(top)];
            if (fetch is not null && odataValues.Any(v => v is not null))
            {
                throw new InputException("--select, --filter, --orderby, --expand and --top apply to OData queries; put them into the FetchXML query instead.");
            }

            if (fetch is not null && result.GetValue(unpublished))
            {
                throw new InputException("--unpublished works with OData queries only: pass --table instead of --fetchxml.");
            }

            var columns = (result.GetValue(select) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var client = context.Connect(context.RequireTarget());
            var service = new RecordService(client);
            var records = fetch is not null
                ? await service.QueryFetchXmlAsync(ReadFetchXml(context, fetch), result.GetValue(formatted), cancellationToken).ConfigureAwait(false)
                : await service.QueryAsync(
                    new RecordQuery(tableName!)
                    {
                        Select = columns,
                        Filter = result.GetValue(filter),
                        OrderBy = result.GetValue(orderBy),
                        Expand = result.GetValue(expand),
                        Top = result.GetValue(top),
                        FormattedValues = result.GetValue(formatted),
                        Unpublished = result.GetValue(unpublished),
                    },
                    cancellationToken).ConfigureAwait(false);

            context.WriteResult(
                new { table = records.Table, count = records.Records.Count, records = records.Records },
                output => WriteRecords(output, records.Records, columns));
        });
        return command;
    }

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var table = TableOption();
        var (data, dataFile) = DataOptions();
        var command = new Command("create", "Create a record and print its ID.") { table, data, dataFile };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var values = ReadData(context, data, dataFile);
            var client = context.ConnectForChanges(context.RequireTarget());
            var logicalName = context.ParseResult.GetRequiredValue(table);
            var id = await new RecordService(client).CreateAsync(logicalName, values, cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { table = logicalName, id }, output => output.WriteLine(id));
        });
        return command;
    }

    private static Command Update(GlobalOptions globals, IServiceProvider services)
    {
        var table = TableOption();
        var id = new Option<Guid>("--id") { Description = "The ID of the record.", HelpName = "guid", Required = true };
        var (data, dataFile) = DataOptions();
        var overwriteDraft = new Option<bool>("--overwrite-draft")
        {
            Description = "Replace the unpublished draft of a form, view, chart or web resource even when it differs from the published version.",
        };
        var command = new Command(
            "update",
            "Change columns of an existing record; never creates one. "
                + "A form, view, chart or web resource whose unpublished draft differs from the published version is left unchanged unless --overwrite-draft is given.")
        {
            table, id, data, dataFile, overwriteDraft,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var values = ReadData(context, data, dataFile);
            var client = context.ConnectForChanges(context.RequireTarget());
            var logicalName = context.ParseResult.GetRequiredValue(table);
            var recordId = context.ParseResult.GetRequiredValue(id);
            await new RecordService(client).UpdateAsync(logicalName, recordId, values, context.ParseResult.GetValue(overwriteDraft), cancellationToken)
                .ConfigureAwait(false);

            context.WriteResult(new { table = logicalName, id = recordId }, output => output.WriteLine($"Updated record {recordId} of table '{logicalName}'."));
        });
        return command;
    }

    private static Option<string> TableOption() => new("--table")
    {
        Description = "The logical name of the table, such as account.",
        HelpName = "table",
        Required = true,
    };

    private static (Option<string?> Data, Option<string?> DataFile) DataOptions() =>
    (
        new Option<string?>("--data")
        {
            Description = "The column values as a JSON object, as the Web API takes them, such as '{\"name\": \"Contoso\"}'.",
            HelpName = "json",
        },
        new Option<string?>("--data-file")
        {
            Description = "The path of a file that holds the column values as a JSON object, instead of --data.",
            HelpName = "path",
        });

    private static JsonElement ReadData(CommandContext context, Option<string?> data, Option<string?> dataFile)
    {
        var inline = context.ParseResult.GetValue(data);
        var file = context.ParseResult.GetValue(dataFile);
        if ((inline is null) == (file is null))
        {
            throw new InputException("Pass the column values with either --data or --data-file.");
        }

        var json = inline ?? ReadFile(context, file!);
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new InputException($"The column values are not valid JSON: {ex.Message}", ex);
        }
    }

    private static string ReadFetchXml(CommandContext context, string value) =>
        value.TrimStart().StartsWith('<') ? value : ReadFile(context, value);

    private static string ReadFile(CommandContext context, string path)
    {
        var fullPath = Path.GetFullPath(path, context.Get<CliSettings>().WorkingDirectory);
        try
        {
            return File.ReadAllText(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot read {fullPath}: {ex.Message}", ex);
        }
    }

    private static void WriteRecords(TextWriter output, IReadOnlyList<JsonElement> records, IReadOnlyList<string> selected)
    {
        if (records.Count == 0)
        {
            output.WriteLine("No records.");
            return;
        }

        // selected columns first, in the order given, then whatever else Dataverse returned, such as the primary key
        var columns = selected
            .Concat(records.SelectMany(r => r.EnumerateObject().Select(p => p.Name)))
            .Where(name => !name.Contains('@', StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var table = new TextTable([.. columns.Select(c => c.ToUpperInvariant())]);
        foreach (var record in records)
        {
            table.Add([.. columns.Select(c => Cell(record, c))]);
        }

        table.Write(output);
    }

    private static string? Cell(JsonElement record, string column)
    {
        if (record.TryGetProperty(column + FormattedValueSuffix, out var formatted) && formatted.ValueKind == JsonValueKind.String)
        {
            return formatted.GetString();
        }

        if (!record.TryGetProperty(column, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True or JsonValueKind.False => value.GetBoolean().ToString(CultureInfo.InvariantCulture).ToLowerInvariant(),
            _ => value.GetRawText(),
        };
    }
}
