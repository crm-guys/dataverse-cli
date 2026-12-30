using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.SiteMaps;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv app sitemap</c> commands.</summary>
internal static class SiteMapCommands
{
    private const string Draft = "The change is saved as a draft; publish the app to take it live.";

    /// <summary>Creates <c>dv app sitemap</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("sitemap", "Show, create and change the site map of a model-driven app: its areas, their groups and the subareas that open pages.")
        {
            Show(globals, services),
            CreateCommand(globals, services),
            Add(
                globals,
                services,
                SiteMapEntryKind.Area,
                "Add an area to a site map, at the end unless --before or --after says otherwise. An area that exists already is left as it is."),
            Add(globals, services, SiteMapEntryKind.Group, "Add a group to an area of a site map. A group that exists already is left as it is."),
            AddSubarea(globals, services),
            Move(globals, services),
            SetTitle(globals, services),
            Remove(globals, services),
        };

    private static Command Show(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var allLanguages = new Option<bool>("--all-languages") { Description = "Add the titles in every language to the --json output, as titles." };
        var language = new Option<int?>("--language")
        {
            Description = "The language code (LCID) of the titles to show, such as 1031. Defaults to the profile's language, else the environment's base language.",
            HelpName = "lcid",
        };
        var command = new Command("show", "Show the areas, groups and subareas of a site map with their IDs, including unpublished changes.") { app, allLanguages, language };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var contents = await Service(context, preview: true, language)
                .GetAsync(context.ParseResult.GetRequiredValue(app), context.ParseResult.GetValue(allLanguages), cancellationToken).ConfigureAwait(false);
            context.WriteResult(contents, output =>
            {
                output.WriteLine($"Site map of app '{contents.App.UniqueName}'{(contents.HasDraft ? ", with unpublished changes" : string.Empty)}:");
                var table = new TextTable("ID", "KIND", "TITLE", "OPENS");
                AddRows(table, contents.Areas, string.Empty);
                table.Write(output);
            });
        });
        return command;
    }

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var target = new TargetOptions();
        var area = Id("--area", "The ID of the area.", "main_area");
        var areaTitle = SchemaOptions.Label("--area-title", "The title of the area. Defaults to the name of the app.", required: false);
        var group = Id("--group", "The ID of the group.", "main_group");
        var groupTitle = SchemaOptions.Label("--group-title", "The title of the group. Defaults to the name of the app.", required: false);
        var solution = new Option<string?>("--solution")
        {
            Description = "The unmanaged solution to add the site map to, normally the one of the app. Defaults to the profile's solution.",
            HelpName = "unique-name",
        };
        var language = LanguageOptions.CommandLanguage();
        var dryRun = DryRun();
        var command = new Command(
            "create",
            "Create the site map of an app that has none, with one area, one group and one subarea, because Dataverse does not save an empty one. "
                + $"An app that has a site map already is left as it is. {Draft}")
        {
            app,
        };
        target.AddTo(command);
        command.Add(area);
        command.Add(areaTitle);
        command.Add(group);
        command.Add(groupTitle);
        command.Add(solution);
        command.Add(language);
        command.Add(dryRun);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var result = context.ParseResult;
            var preview = result.GetValue(dryRun);
            var subarea = target.Read(context);
            var change = await Service(context, preview, language).CreateAsync(
                result.GetRequiredValue(app),
                new NewSiteMapEntry(SiteMapEntryKind.Area, result.GetRequiredValue(area), result.GetValue(areaTitle)),
                new NewSiteMapEntry(SiteMapEntryKind.Group, result.GetRequiredValue(group), result.GetValue(groupTitle)),
                subarea,
                context.RequireSolution(context.RequireTarget(), solution),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "add");
        });
        return command;
    }

    private static Command Add(GlobalOptions globals, IServiceProvider services, SiteMapEntryKind kind, string description)
    {
        var app = AppCommands.App();
        var id = new Option<string>("--id")
        {
            Description = $"The ID of the new {Word(kind)}, such as cts_sales: letters, digits and underscores, used only once in the site map.",
            HelpName = "id",
            Required = true,
        };
        var title = SchemaOptions.Label("--title", "The title.", required: true);
        var language = LanguageOptions.CommandLanguage();
        var dryRun = DryRun();
        var position = new PositionOptions(kind);
        var command = new Command($"add-{Word(kind)}", $"{description} {Draft}") { app, id, title };
        position.AddTo(command);
        command.Add(language);
        command.Add(dryRun);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(dryRun);
            var change = await Service(context, preview, language).AddAsync(
                context.ParseResult.GetRequiredValue(app),
                new NewSiteMapEntry(kind, context.ParseResult.GetRequiredValue(id), context.ParseResult.GetValue(title)),
                position.Read(context),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "add");
        });
        return command;
    }

    private static Command AddSubarea(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var target = new TargetOptions();
        var position = new PositionOptions(SiteMapEntryKind.Subarea);
        var language = LanguageOptions.CommandLanguage();
        var dryRun = DryRun();
        var command = new Command(
            "add-subarea",
            "Add a subarea to a group of a site map. It opens a table, a dashboard, a web resource or a web address. "
                + $"A table that is not in the app yet is added to it. A subarea that exists already is left as it is. {Draft}")
        {
            app,
        };
        target.AddTo(command);
        position.AddTo(command);
        command.Add(language);
        command.Add(dryRun);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(dryRun);
            var change = await Service(context, preview, language)
                .AddAsync(context.ParseResult.GetRequiredValue(app), target.Read(context), position.Read(context), preview, cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "add");
        });
        return command;
    }

    private static Command Move(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var ids = new Option<string[]>("--id")
        {
            Description = "The ID of an entry. Repeat to move several of one level; they end up next to each other in the order given.",
            HelpName = "id",
            Required = true,
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = false,
        };
        var to = new Option<string?>("--to") { Description = "The area to move groups to, or the group to move subareas to; they go to its end.", HelpName = "id" };
        var before = new Option<string?>("--before") { Description = "The entry of the same level to move them before.", HelpName = "id" };
        var after = new Option<string?>("--after") { Description = "The entry of the same level to move them after.", HelpName = "id" };
        var dryRun = DryRun();
        var command = new Command("move", $"Move areas, groups or subareas, to sort them or to put them into another area or group. {Draft}")
        {
            app, ids, to, before, after, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(dryRun);
            var position = new SiteMapPosition
            {
                Into = context.ParseResult.GetValue(to),
                Before = context.ParseResult.GetValue(before),
                After = context.ParseResult.GetValue(after),
            };
            var change = await Service(context, preview)
                .MoveAsync(context.ParseResult.GetRequiredValue(app), context.ParseResult.GetRequiredValue(ids), position, preview, cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "move");
        });
        return command;
    }

    private static Command SetTitle(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var id = new Option<string>("--id") { Description = "The ID of the area, group or subarea.", HelpName = "id", Required = true };
        var title = SchemaOptions.Label("--title", "The new title. Only the languages given change; the others keep their text.", required: true);
        var language = LanguageOptions.CommandLanguage();
        var dryRun = DryRun();
        var command = new Command("set-title", $"Change the title of an area, group or subarea. {Draft}") { app, id, title, language, dryRun };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(dryRun);
            var change = await Service(context, preview, language).SetTitleAsync(
                context.ParseResult.GetRequiredValue(app),
                context.ParseResult.GetRequiredValue(id),
                context.ParseResult.GetValue(title)!,
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "change the title of");
        });
        return command;
    }

    private static Command Remove(GlobalOptions globals, IServiceProvider services)
    {
        var app = AppCommands.App();
        var id = new Option<string>("--id") { Description = "The ID of the area, group or subarea.", HelpName = "id", Required = true };
        var withContents = new Option<bool>("--with-contents") { Description = "Remove an area or group that is not empty, with everything in it." };
        var dryRun = DryRun();
        var command = new Command("remove", $"Remove an area, group or subarea from a site map. What it opens stays in the app. {Draft}")
        {
            app, id, withContents, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var preview = context.ParseResult.GetValue(dryRun);
            var change = await Service(context, preview).RemoveAsync(
                context.ParseResult.GetRequiredValue(app),
                context.ParseResult.GetRequiredValue(id),
                context.ParseResult.GetValue(withContents),
                preview,
                cancellationToken).ConfigureAwait(false);
            Write(context, change, preview, "remove");
        });
        return command;
    }

    private static SiteMapService Service(CommandContext context, bool preview, Option<int?>? language = null)
    {
        var target = context.RequireTarget();
        return new SiteMapService(context.ConnectForChanges(target, preview))
        {
            Notice = context.Notice,
            Language = (language is null ? null : context.ParseResult.GetValue(language)) ?? target.Profile?.Profile.Language,
        };
    }

    private static Option<bool> DryRun() => new("--dry-run") { Description = "Show what would change, and change nothing." };

    private static Option<string> Id(string name, string description, string value) => new(name)
    {
        Description = $"{description} Defaults to {value}.",
        HelpName = "id",
        DefaultValueFactory = _ => value,
    };

    private static string Word(SiteMapEntryKind kind) => kind.ToString().ToLowerInvariant();

    private static void AddRows(TextTable table, IEnumerable<SiteMapEntry> entries, string indent)
    {
        foreach (var entry in entries)
        {
            table.Add(indent + entry.Id, Word(entry.Kind), entry.Title, entry.Target is { } target ? Describe(target) : null);
            AddRows(table, entry.Entries ?? [], indent + "  ");
        }
    }

    private static string Describe(SiteMapTarget target) => target.Kind switch
    {
        SiteMapTargetKind.Table => $"table {target.Value}",
        SiteMapTargetKind.Dashboard => $"dashboard {target.Value}",
        SiteMapTargetKind.WebResource => $"web resource {target.Value}",
        _ => target.Value,
    };

    private static void Write(CommandContext context, SiteMapChange change, bool preview, string verb) => context.WriteResult(
        new { change.App, change.SiteMap, dryRun = preview, change.Action, change.Entries, change.AddedTable, change.Differences, change.HadDraft },
        output => WriteText(output, change, preview, verb));

    private static void WriteText(TextWriter output, SiteMapChange change, bool preview, string verb)
    {
        var app = change.App.UniqueName;
        output.WriteLine(change.Action switch
        {
            SiteMapAction.Create => $"{(preview ? "Would create" : "Created")} the site map of app '{app}':",
            SiteMapAction.Connect => $"{(preview ? "Would connect" : "Connected")} the site map '{change.SiteMap.UniqueName}', which exists already, to app '{app}'. "
                + "It keeps its entries; see them with 'dv app sitemap show'.",
            SiteMapAction.Change => $"{(preview ? "Would change" : "Changed")} {(change.Entries.Count > 0 ? "the site map of " : string.Empty)}app '{app}':",
            _ => $"Nothing to change in the site map of app '{app}'.",
        });
        foreach (var entry in change.Entries)
        {
            output.WriteLine($"  {verb} {entry}");
        }

        if (change.AddedTable is { } table)
        {
            output.WriteLine($"  add table '{table}' to the app");
        }

        if (change.Differences.Count > 0)
        {
            output.WriteLine($"The entry exists already, but with another {string.Join(" and another ", change.Differences)}. It was left as it is; "
                + "use 'dv app sitemap set-title' or 'move', or remove it to add it anew.");
        }

        var publish = $"dv publish --app {app}";
        if (change.HadDraft)
        {
            output.WriteLine(change.Action == SiteMapAction.None
                ? $"The site map has unpublished changes, possibly someone else's work. Take them live with: {publish}"
                : $"The site map had unpublished changes before, possibly someone else's work. Publishing takes them live too: {publish}");
        }
        else if (change.Action != SiteMapAction.None && !preview)
        {
            output.WriteLine($"Saved as a draft. Take it live with: {publish}");
        }
    }

    private sealed class TargetOptions
    {
        private readonly Option<string?> _table = new("--table") { Description = "Open the views of this table.", HelpName = "logical-name" };

        private readonly Option<Guid?> _dashboard = new("--dashboard") { Description = "Open this dashboard (formid).", HelpName = "id" };

        private readonly Option<string?> _webResource = new("--web-resource")
        {
            Description = "Open this web resource, such as cts_/pages/start.html.",
            HelpName = "name",
        };

        private readonly Option<string?> _url = new("--url") { Description = "Open this web address, such as https://contoso.com/help.", HelpName = "address" };

        private readonly Option<string?> _id = new("--id")
        {
            Description = "The ID of the new subarea: letters, digits and underscores, used only once in the site map. Defaults to the name of the table; required without one.",
            HelpName = "id",
        };

        private readonly Option<LabelText?> _title = SchemaOptions.Label(
            "--title", "The title of the subarea. Defaults to the plural name of the table; required without one.", required: false);

        internal void AddTo(Command command)
        {
            command.Add(_table);
            command.Add(_dashboard);
            command.Add(_webResource);
            command.Add(_url);
            command.Add(_id);
            command.Add(_title);
        }

        internal NewSiteMapEntry Read(CommandContext context)
        {
            var result = context.ParseResult;
            var table = result.GetValue(_table)?.ToLowerInvariant();
            List<SiteMapTarget> targets = [];
            AddTarget(SiteMapTargetKind.Table, table);
            AddTarget(SiteMapTargetKind.Dashboard, result.GetValue(_dashboard)?.ToString());
            AddTarget(SiteMapTargetKind.WebResource, result.GetValue(_webResource));
            AddTarget(SiteMapTargetKind.Url, result.GetValue(_url));
            if (targets.Count != 1)
            {
                throw new InputException("Name what the subarea opens with one of --table, --dashboard, --web-resource and --url.");
            }

            var id = result.GetValue(_id) ?? table ?? throw new InputException("Pass --id: only a subarea that opens a table can do without.");
            var title = result.GetValue(_title);
            return title is null && table is null
                ? throw new InputException("Pass --title: only a subarea that opens a table can do without.")
                : new NewSiteMapEntry(SiteMapEntryKind.Subarea, id, title) { Target = targets[0] };

            void AddTarget(SiteMapTargetKind kind, string? value)
            {
                if (value is not null)
                {
                    targets.Add(new SiteMapTarget(kind, value));
                }
            }
        }
    }

    private sealed class PositionOptions
    {
        private readonly SiteMapEntryKind _kind;
        private readonly Option<string?>? _into;
        private readonly Option<string?> _before;
        private readonly Option<string?> _after;

        internal PositionOptions(SiteMapEntryKind kind)
        {
            _kind = kind;
            var word = Word(kind);
            if (kind != SiteMapEntryKind.Area)
            {
                var parent = Word(kind - 1);
                _into = new Option<string?>($"--{parent}") { Description = $"The ID of the {parent} the {word} goes into, at its end.", HelpName = "id" };
            }

            _before = new Option<string?>("--before") { Description = $"The ID of the {word} to go before.", HelpName = "id" };
            _after = new Option<string?>("--after") { Description = $"The ID of the {word} to go after.", HelpName = "id" };
        }

        internal void AddTo(Command command)
        {
            if (_into is not null)
            {
                command.Add(_into);
            }

            command.Add(_before);
            command.Add(_after);
        }

        internal SiteMapPosition Read(CommandContext context)
        {
            var position = new SiteMapPosition
            {
                Into = _into is null ? null : context.ParseResult.GetValue(_into),
                Before = context.ParseResult.GetValue(_before),
                After = context.ParseResult.GetValue(_after),
            };
            return _into is null || (position.Into ?? position.Before ?? position.After) is not null
                ? position
                : throw new InputException($"Say where the {Word(_kind)} goes, with {_into.Name}, --before or --after.");
        }
    }
}
