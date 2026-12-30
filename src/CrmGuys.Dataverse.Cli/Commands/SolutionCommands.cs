using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv solution</c> commands.</summary>
internal static class SolutionCommands
{
    /// <summary>Creates <c>dv solution</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("solution", "List, create and select solutions, list their components and add existing ones, and manage their versions.")
        {
            List(globals, services),
            CreateCommand(globals, services),
            Select(globals, services),
            ListComponents(globals, services),
            AddComponent(globals, services),
            new Command("version", "Get, set and increment the version of a solution.")
            {
                VersionGet(globals, services),
                VersionSet(globals, services),
                VersionIncrement(globals, services),
            },
        };

    private static Command List(GlobalOptions globals, IServiceProvider services)
    {
        var includeManaged = new Option<bool>("--include-managed") { Description = "List managed solutions too." };
        var name = new Option<string?>("--name")
        {
            Description = "Only solutions whose unique name or display name contains this text, case-insensitive. "
                + "The text is matched as written, without wildcards.",
            HelpName = "text",
            CustomParser = result => ParseSearchText(result),
        };
        var publisher = new Option<string?>("--publisher")
        {
            Description = "Only solutions of this publisher. An unknown publisher is an error.",
            HelpName = "unique-name",
            CustomParser = result => ParseText(result, "--publisher"),
        };
        var command = new Command("list", "List the visible unmanaged solutions, optionally only those that match a name or a publisher.")
        {
            includeManaged, name, publisher,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var client = context.Connect(context.RequireTarget());
            var filter = new SolutionFilter
            {
                IncludeManaged = context.ParseResult.GetValue(includeManaged),
                Name = context.ParseResult.GetValue(name),
                Publisher = context.ParseResult.GetValue(publisher),
            };
            var solutions = await new SolutionService(client).ListAsync(filter, cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { solutions }, output =>
            {
                var table = new TextTable("UNIQUE NAME", "VERSION", "PUBLISHER", "MANAGED", "DISPLAY NAME");
                foreach (var s in solutions)
                {
                    table.Add(s.UniqueName, s.Version, s.Publisher.UniqueName, s.IsManaged ? "yes" : "no", s.DisplayName);
                }

                table.Write(output);
            });
        });
        return command;
    }

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var uniqueName = new Option<string>("--unique-name")
        {
            Description = "The unique name: a letter, then letters, digits and '_', at most 65 characters.",
            Required = true,
        };
        var displayName = new Option<string>("--display-name") { Description = "The display name.", Required = true };
        var publisher = new Option<string?>("--publisher")
        {
            Description = "The unique name of the solution's publisher. Defaults to the profile's publisher.",
        };
        var version = new Option<SolutionVersion?>("--version")
        {
            Description = "The initial version. Defaults to 1.0.0.0.",
            CustomParser = result => ParseVersion(result),
        };
        var description = new Option<string?>("--description") { Description = "The description." };
        var command = new Command("create", "Create an unmanaged solution.") { uniqueName, displayName, publisher, version, description };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var target = context.RequireTarget();
            var publisherName = context.ParseResult.GetValue(publisher) ?? target.Profile?.Profile.Publisher?.UniqueName
                ?? throw new InputException(target.ProfileName is { } name
                    ? $"Profile '{name}' has no publisher: pass --publisher, or select a solution of the publisher with 'dv solution select'."
                    : "Pass --publisher: a run without a profile has no default publisher.");
            var client = context.ConnectForChanges(target);
            var owner = await new PublisherService(client).FindAsync(publisherName, cancellationToken).ConfigureAwait(false)
                ?? throw new DataverseException($"Publisher '{publisherName}' does not exist in {target.Environment}.");
            var values = new NewSolution(
                context.ParseResult.GetRequiredValue(uniqueName),
                context.ParseResult.GetRequiredValue(displayName),
                owner,
                context.ParseResult.GetValue(version),
                context.ParseResult.GetValue(description));
            var solution = await new SolutionService(client).CreateAsync(values, cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { solution }, output =>
            {
                output.WriteLine($"Created solution '{solution.UniqueName}' {solution.Version} of publisher '{owner.UniqueName}'.");
                output.WriteLine($"Select it for the profile with: dv solution select {solution.UniqueName}");
            });
        });
        return command;
    }

    private static Command Select(GlobalOptions globals, IServiceProvider services)
    {
        var uniqueName = new Argument<string>("unique-name") { Description = "The unique name of the solution." };
        var command = new Command("select", "Store a solution and its publisher in the profile, as defaults for later commands.") { uniqueName };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var resolved = context.RequireProfile();
            var profile = resolved.Profile;
            var client = context.Connect(ConnectionTarget.ForProfile(resolved));
            var solution = await new SolutionService(client)
                .GetAsync(context.ParseResult.GetRequiredValue(uniqueName), cancellationToken).ConfigureAwait(false);
            if (solution.IsManaged)
            {
                throw new InputException($"Solution '{solution.UniqueName}' is managed; select an unmanaged solution to develop in.");
            }

            var updated = profile with
            {
                Solution = new ProfileSolution(solution.UniqueName, solution.Id),
                Publisher = new ProfilePublisher(solution.Publisher.UniqueName, solution.Publisher.Id, solution.Publisher.Prefix),
            };
            context.Get<ProfileStore>().Update(updated);

            context.WriteResult(new { profile = updated }, output =>
                output.WriteLine(
                    $"Profile '{updated.Name}' now uses solution '{solution.UniqueName}' and publisher '{solution.Publisher.UniqueName}' (prefix {solution.Publisher.Prefix})."));
        });
        return command;
    }

    private static Command ListComponents(GlobalOptions globals, IServiceProvider services)
    {
        var type = new Option<string?>("--type")
        {
            Description = "Only components of this type, as a flat list in which each names the component it belongs to: "
                + "a type name such as table, column, form, view, webResource, modelDrivenApp or appsetting, or a component type number.",
            HelpName = "type",
        };
        var solutionOption = SolutionOption();
        var command = new Command(
            "list-components",
            "List the components of a solution by type and name, the parts of a table or app nested below it. "
                + "A table's behavior says what it brings along: its properties and every part (all), "
                + "its properties and the listed parts (withoutSubcomponents), or only the listed parts (shell).")
        {
            type, solutionOption,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var (target, uniqueName) = Target(context, solutionOption);
            var typeName = context.ParseResult.GetValue(type);
            var listing = await new ComponentListService(context.Connect(target))
                .ListAsync(uniqueName, typeName, cancellationToken).ConfigureAwait(false);

            context.WriteResult(listing, output => WriteListing(output, listing, typeName));
        });
        return command;
    }

    private static Command AddComponent(GlobalOptions globals, IServiceProvider services)
    {
        var form = new Option<Guid?>("--form")
        {
            Description = "The ID of a form (systemformid). Its table comes along as a shell when the solution does not hold it yet.",
            HelpName = "id",
        };
        var view = new Option<Guid?>("--view")
        {
            Description = "The ID of a system view (savedqueryid). Its table comes along as a shell when the solution does not hold it yet.",
            HelpName = "id",
        };
        var webResource = new Option<string?>("--web-resource")
        {
            Description = "The name of a web resource, such as cts_/scripts/main.js.",
            HelpName = "name",
        };
        var table = new Option<string?>("--table")
        {
            Description = "The logical name of a table. It is added as a shell: without its columns, forms, views or properties. "
                + "With --column, the table the column belongs to.",
            HelpName = "logical-name",
        };
        var column = new Option<string?>("--column")
        {
            Description = "The logical name of a column of the table given by --table. "
                + "Its table comes along as a shell when the solution does not hold it yet.",
            HelpName = "logical-name",
        };
        var includeRequired = new Option<bool>("--include-required") { Description = "Also add the components that the component requires." };
        var solutionOption = SolutionOption();
        var command = new Command(
            "add-component",
            "Add an existing form, view, web resource, table or column to an unmanaged solution without changing it. "
                + "A component the solution holds already is left as it is.")
        {
            form, view, webResource, table, column, includeRequired, solutionOption,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var formId = context.ParseResult.GetValue(form);
            var viewId = context.ParseResult.GetValue(view);
            var webResourceName = context.ParseResult.GetValue(webResource);
            var tableName = context.ParseResult.GetValue(table);
            var columnName = context.ParseResult.GetValue(column);
            if (columnName is not null && tableName is null)
            {
                throw new InputException("--column needs --table, the table the column belongs to.");
            }

            var given = new object?[] { formId, viewId, webResourceName, tableName }.Count(value => value is not null);
            if (given != 1)
            {
                throw new InputException("Name one component: --form, --view, --web-resource, --table, or --table with --column.");
            }

            var (target, uniqueName) = Target(context, solutionOption);
            var components = new SolutionComponentService(context.ConnectForChanges(target));
            var required = context.ParseResult.GetValue(includeRequired);
            var addition = formId is { } formValue ? await components.AddFormAsync(uniqueName, formValue, required, cancellationToken).ConfigureAwait(false)
                : viewId is { } viewValue ? await components.AddViewAsync(uniqueName, viewValue, required, cancellationToken).ConfigureAwait(false)
                : webResourceName is not null ? await components.AddWebResourceAsync(uniqueName, webResourceName, required, cancellationToken).ConfigureAwait(false)
                : columnName is not null ? await components.AddColumnAsync(uniqueName, tableName!, columnName, required, cancellationToken).ConfigureAwait(false)
                : await components.AddTableAsync(uniqueName, tableName!, required, cancellationToken).ConfigureAwait(false);

            context.WriteResult(addition, output => WriteAddition(output, addition));
        });
        return command;
    }

    private static Command VersionGet(GlobalOptions globals, IServiceProvider services)
    {
        var solutionOption = SolutionOption();
        var command = new Command("get", "Show the version of a solution.") { solutionOption };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var (target, uniqueName) = Target(context, solutionOption);
            var client = context.Connect(target);
            var solution = await new SolutionService(client).GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { uniqueName = solution.UniqueName, version = solution.Version }, output => output.WriteLine(solution.Version));
        });
        return command;
    }

    private static Command VersionSet(GlobalOptions globals, IServiceProvider services)
    {
        var solutionOption = SolutionOption();
        var version = new Argument<SolutionVersion>("version")
        {
            Description = "The new version: two to four numbers separated by dots, such as 1.2.0.0.",
            CustomParser = result => ParseVersion(result) ?? default,
        };
        var command = new Command("set", "Set the version of a solution.") { version, solutionOption };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var (target, uniqueName) = Target(context, solutionOption);
            var client = context.ConnectForChanges(target);
            var change = await new SolutionService(client)
                .SetVersionAsync(uniqueName, context.ParseResult.GetRequiredValue(version), cancellationToken).ConfigureAwait(false);
            WriteChange(context, change);
        });
        return command;
    }

    private static Command VersionIncrement(GlobalOptions globals, IServiceProvider services)
    {
        var solutionOption = SolutionOption();
        var part = new Argument<string>("part")
        {
            Description = "The part to increment; the parts after it are reset to zero.",
            HelpName = "major|minor|build|revision",
        };
        part.AcceptOnlyFromAmong(StringComparer.OrdinalIgnoreCase, "major", "minor", "build", "revision");
        var command = new Command("increment", "Increment the version of a solution.") { part, solutionOption };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var (target, uniqueName) = Target(context, solutionOption);
            var client = context.ConnectForChanges(target);
            var change = await new SolutionService(client)
                .IncrementVersionAsync(uniqueName, Enum.Parse<SolutionVersionPart>(context.ParseResult.GetRequiredValue(part), ignoreCase: true), cancellationToken).ConfigureAwait(false);
            WriteChange(context, change);
        });
        return command;
    }

    private static Option<string?> SolutionOption() => new("--solution")
    {
        Description = "The unique name of the solution. Defaults to the profile's solution.",
        HelpName = "unique-name",
    };

    private static (ConnectionTarget Target, string UniqueName) Target(CommandContext context, Option<string?> solutionOption)
    {
        var target = context.RequireTarget();
        var uniqueName = context.ParseResult.GetValue(solutionOption) ?? target.Profile?.Profile.Solution?.UniqueName
            ?? throw new InputException(target.ProfileName is { } name
                ? $"Profile '{name}' has no solution: pass --solution, or select one with 'dv solution select'."
                : "Pass --solution: a run without a profile has no default solution.");
        return (target, uniqueName);
    }

    private static void WriteChange(CommandContext context, SolutionVersionChange change) =>
        context.WriteResult(change, output =>
            output.WriteLine($"Solution '{change.UniqueName}': {change.PreviousVersion} -> {change.Version}"));

    private static void WriteListing(TextWriter output, ComponentListing listing, string? type)
    {
        var rows = Flatten(listing.Components, parent: null)
            .OrderBy(row => row.Component.ComponentType)
            .ThenBy(row => row.Parent, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Component.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (rows.Count == 0)
        {
            output.WriteLine(type is null
                ? $"Solution '{listing.Solution}' holds no components."
                : $"Solution '{listing.Solution}' holds no components of type '{type}'.");
            return;
        }

        var table = new TextTable("TYPE", "NAME", "PARENT", "BEHAVIOR", "ID");
        foreach (var (component, parent) in rows)
        {
            var behavior = component.Behavior switch
            {
                TableBehavior.All => "all",
                TableBehavior.WithoutSubcomponents => "withoutSubcomponents",
                TableBehavior.Shell => "shell",
                _ => null,
            };
            table.Add(
                component.Type ?? component.ComponentType.ToString(CultureInfo.InvariantCulture),
                component.Name,
                parent,
                behavior,
                component.Id.ToString());
        }

        table.Write(output);
    }

    private static IEnumerable<(ListedComponent Component, string? Parent)> Flatten(IEnumerable<ListedComponent> components, string? parent) =>
        components.SelectMany(component =>
            Flatten(component.Components ?? [], component.Name).Prepend((component, parent ?? component.Parent?.Name)));

    private static void WriteAddition(TextWriter output, ComponentAddition addition)
    {
        const string Shell = "as a shell, without its columns, forms, views or properties";
        var component = addition.Component;
        if (addition.TableAddedToSolution)
        {
            output.WriteLine($"Added table '{component.Table}' to solution '{addition.Solution}' {Shell}.");
        }

        var what = component.Kind switch
        {
            ComponentKind.Table => $"table '{component.Name}'",
            ComponentKind.WebResource => $"web resource '{component.Name}'",
            var kind => component.Table is null
                ? $"{kind.ToString().ToLowerInvariant()} '{component.Name}'"
                : $"{kind.ToString().ToLowerInvariant()} '{component.Name}' of table '{component.Table}'",
        };
        output.WriteLine(
            !addition.AddedToSolution ? $"Solution '{addition.Solution}' holds {what} already; left it unchanged."
            : component.Kind == ComponentKind.Table ? $"Added {what} to solution '{addition.Solution}' {Shell}."
            : $"Added {what} to solution '{addition.Solution}'.");
    }

    private static SolutionVersion? ParseVersion(ArgumentResult result)
    {
        var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
        if (SolutionVersion.TryParse(value, out var version))
        {
            return version;
        }

        result.AddError($"'{value}' is not a valid solution version: use two to four numbers separated by dots, such as 1.0.0.0.");
        return null;
    }

    private static string? ParseSearchText(ArgumentResult result)
    {
        var value = ParseText(result, "--name");
        if (value is not null && value.AsSpan().IndexOfAny('*', '?') >= 0)
        {
            result.AddError(
                $"--name matches '{value}' as written and knows no wildcards such as '*' or '?'. "
                    + "To search by pattern, use 'dv record query --table solution --filter'.");
            return null;
        }

        return value;
    }

    private static string? ParseText(ArgumentResult result, string option)
    {
        var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
        if (string.IsNullOrWhiteSpace(value))
        {
            result.AddError($"{option} needs a value that is not empty.");
            return null;
        }

        return value;
    }
}
