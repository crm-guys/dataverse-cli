using System.CommandLine;
using CrmGuys.Dataverse.Core.Forms;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv form</c> commands.</summary>
internal static class FormCommands
{
    private const string Draft = "The change is saved as a draft; publish the table to take it live.";

    /// <summary>Creates <c>dv form</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("form", "Add scripts to forms and register their functions for events.")
        {
            AddLibrary(globals, services),
            AddHandler(globals, services),
            RemoveLibrary(globals, services),
            RemoveHandler(globals, services),
        };

    private static Command AddLibrary(GlobalOptions globals, IServiceProvider services)
    {
        var target = new TargetOptions();
        var first = new Option<bool>("--first")
        {
            Description = "Load the script before the others, as a library they use needs it, instead of after them. A script that is on the form already is not moved.",
        };
        var command = new Command("add-library", $"Add a script to a form. A script that is on the form already is left as it is. {Draft}");
        target.AddTo(command);
        command.Add(first);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(target.DryRun);
            var change = await Service(context, preview).AddLibraryAsync(
                context.ParseResult.GetRequiredValue(target.Table),
                context.ParseResult.GetRequiredValue(target.Form),
                context.ParseResult.GetRequiredValue(target.Library),
                context.ParseResult.GetValue(first),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview);
        });
        return command;
    }

    private static Command AddHandler(GlobalOptions globals, IServiceProvider services)
    {
        var target = new TargetOptions();
        var handler = new HandlerOptions();
        var parameters = new Option<string?>("--parameters")
        {
            Description = "Further parameters of the function, separated by commas and written as in JavaScript, such as \"'name', 5\".",
            HelpName = "list",
        };
        var noContext = new Option<bool>("--no-execution-context")
        {
            Description = "Do not pass the execution context as the first parameter.",
        };
        var command = new Command(
            "add-handler",
            "Register a function of a script for an event of a form, after the functions that are there, and add the script when the form does not have it yet. "
                + $"A function that is registered for the event already is left as it is. {Draft}");
        target.AddTo(command);
        handler.AddTo(command);
        command.Add(parameters);
        command.Add(noContext);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(target.DryRun);
            var change = await Service(context, preview).AddHandlerAsync(
                context.ParseResult.GetRequiredValue(target.Table),
                context.ParseResult.GetRequiredValue(target.Form),
                context.ParseResult.GetRequiredValue(target.Library),
                handler.Read(context) with
                {
                    Parameters = context.ParseResult.GetValue(parameters),
                    PassExecutionContext = !context.ParseResult.GetValue(noContext),
                },
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, change.Handler);
        });
        return command;
    }

    private static Command RemoveLibrary(GlobalOptions globals, IServiceProvider services)
    {
        var target = new TargetOptions();
        var command = new Command(
            "remove-library",
            $"Remove a script from a form; the web resource stays. Fails while the form still calls functions of the script. {Draft}");
        target.AddTo(command);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(target.DryRun);
            var change = await Service(context, preview).RemoveLibraryAsync(
                context.ParseResult.GetRequiredValue(target.Table),
                context.ParseResult.GetRequiredValue(target.Form),
                context.ParseResult.GetRequiredValue(target.Library),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview);
        });
        return command;
    }

    private static Command RemoveHandler(GlobalOptions globals, IServiceProvider services)
    {
        var target = new TargetOptions();
        var handler = new HandlerOptions();
        var command = new Command("remove-handler", $"Remove a function from an event of a form; its script stays on the form. {Draft}");
        target.AddTo(command);
        handler.AddTo(command);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(target.DryRun);
            var change = await Service(context, preview).RemoveHandlerAsync(
                context.ParseResult.GetRequiredValue(target.Table),
                context.ParseResult.GetRequiredValue(target.Form),
                context.ParseResult.GetRequiredValue(target.Library),
                handler.Read(context),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, new { change.Handler!.Event, change.Handler.Function, change.Handler.Column, change.Handler.Tab });
        });
        return command;
    }

    private static FormService Service(CommandContext context, bool preview) =>
        new(context.ConnectForChanges(context.RequireTarget(), preview)) { Notice = context.Notice };

    private static void Write(CommandContext context, FormChange change, bool preview, object? handler = null) => context.WriteResult(
        new { change.Form, change.Library, handler, dryRun = preview, change.Changes, change.Differences, change.HadDraft },
        output => WriteText(output, change, preview));

    private static void WriteText(TextWriter output, FormChange change, bool preview)
    {
        var form = FormService.Describe(change.Form);
        if (change.Changes.Count == 0)
        {
            output.WriteLine($"Nothing to change on {form}.");
        }
        else
        {
            output.WriteLine($"{(preview ? "Would change" : "Changed")} {form}:");
            foreach (var action in change.Changes)
            {
                output.WriteLine($"  {Describe(action, change)}");
            }
        }

        if (change.Differences.Count > 0)
        {
            output.WriteLine(change.Handler is { } handler
                ? $"The form calls {handler.Function} already, but with another setting for {string.Join(", ", change.Differences)}. "
                    + "It was left as it is; remove it with 'dv form remove-handler' to register it anew."
                : $"The form has '{change.Library}' already, but not as its first script. It was left where it is; remove it with 'dv form remove-library' to add it anew.");
        }

        var publish = $"dv publish --table {change.Form.Table}";
        if (change.HadDraft)
        {
            output.WriteLine(change.Changes.Count == 0
                ? $"The form has unpublished changes, possibly someone else's work. Take them live with: {publish}"
                : $"The form had unpublished changes before, possibly someone else's work. Publishing takes them live too: {publish}");
        }
        else if (change.Changes.Count > 0 && !preview)
        {
            output.WriteLine($"Saved as a draft. Take it live with: {publish}");
        }
    }

    private static string Describe(FormChangeAction action, FormChange change) => action switch
    {
        FormChangeAction.AddLibrary => $"add script '{change.Library}'",
        FormChangeAction.RemoveLibrary => $"remove script '{change.Library}'",
        FormChangeAction.AddHandler => $"call {change.Handler!.Function} on {Event(change.Handler)}",
        _ => $"no longer call {change.Handler!.Function} on {Event(change.Handler)}",
    };

    private static string Event(FormHandler handler)
    {
        var name = handler.Event.ToString().ToLowerInvariant();
        return (handler.Column ?? handler.Tab) is { } source ? $"{name} of '{source}'" : name;
    }

    private sealed class TargetOptions
    {
        internal Option<string> Table { get; } = new("--table")
        {
            Description = "The logical name of the table the form belongs to.",
            HelpName = "logical-name",
            Required = true,
        };

        internal Option<string> Form { get; } = new("--form")
        {
            Description = "The name of a main or quick create form, in the language of the signed-in user, or its ID. "
                + "The ID is the same for every user and needed when several forms have the name.",
            HelpName = "name|id",
            Required = true,
        };

        internal Option<string> Library { get; } = new("--library")
        {
            Description = "The name of the script's web resource, such as cts_/scripts/account.js.",
            HelpName = "name",
            Required = true,
        };

        internal Option<bool> DryRun { get; } = new("--dry-run") { Description = "Show what would change, and change nothing." };

        internal void AddTo(Command command)
        {
            command.Add(Table);
            command.Add(Form);
            command.Add(Library);
            command.Add(DryRun);
        }
    }

    private sealed class HandlerOptions
    {
        private readonly Option<FormEvent> _event = new("--event")
        {
            Description = "The event: onload, onsave, onchange of a column (--column) or tabstatechange of a tab (--tab).",
            HelpName = "onload|onsave|onchange|tabstatechange",
            Required = true,
            CustomParser = result =>
            {
                var value = result.Tokens[0].Value;
                foreach (var formEvent in Enum.GetValues<FormEvent>())
                {
                    if (string.Equals(formEvent.ToString(), value, StringComparison.OrdinalIgnoreCase))
                    {
                        return formEvent;
                    }
                }

                result.AddError($"'{value}' is not an event: use onload, onsave, onchange or tabstatechange.");
                return default;
            },
        };

        private readonly Option<string> _function = new("--function")
        {
            Description = "The name of the function, such as Contoso.Account.onLoad.",
            HelpName = "name",
            Required = true,
        };

        private readonly Option<string?> _column = new("--column") { Description = "The logical name of the column, for onchange.", HelpName = "logical-name" };

        private readonly Option<string?> _tab = new("--tab") { Description = "The name of the tab, not its label, or its ID, for tabstatechange.", HelpName = "name|id" };

        internal void AddTo(Command command)
        {
            command.Add(_event);
            command.Add(_column);
            command.Add(_tab);
            command.Add(_function);
        }

        internal FormHandler Read(CommandContext context) =>
            new(context.ParseResult.GetValue(_event), context.ParseResult.GetRequiredValue(_function))
            {
                Column = context.ParseResult.GetValue(_column),
                Tab = context.ParseResult.GetValue(_tab),
            };
    }
}
