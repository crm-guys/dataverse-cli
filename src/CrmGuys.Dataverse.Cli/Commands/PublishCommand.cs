using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Customizations;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv publish</c> command.</summary>
internal static class PublishCommand
{
    /// <summary>Creates <c>dv publish</c>.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services)
    {
        var tables = Names(
            "--table",
            "The logical name of a table. Publishes all its unpublished changes, such as forms, views, columns and ribbon, also those of other people. Repeat for more tables.",
            "logical-name");
        var choices = Names("--choice", "The name of a global choice. Repeat for more choices.", "name");
        var webResources = Names("--web-resource", "The name of a web resource, such as cts_/scripts/main.js. Repeat for more web resources.", "name");
        var apps = Names("--app", "The unique name of a model-driven app, such as cts_sales. Repeat for more apps.", "unique-name");
        var all = new Option<bool>("--all")
        {
            Description = "Publish all customizations of the environment. Runs as a system job, which dv waits for.",
        };
        var dryRun = new Option<bool>("--dry-run")
        {
            Description = "List the drafts of forms, views, charts and web resources that publishing would take live, and publish nothing.",
        };
        var command = new Command(
            "publish",
            "Publish customizations, so that apps show them and solution exports contain them. "
                + "Lists the drafts of forms, views, charts and web resources that go live; drafts of columns, table properties, the ribbon, choices and apps are not listed. "
                + $"While another customization runs in the environment, such as a solution import, keeps trying for about {PublishService.LockWaitLimit.TotalMinutes:0} minutes.")
        {
            tables, choices, webResources, apps, all, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var request = new PublishRequest
            {
                Tables = context.ParseResult.GetValue(tables) ?? [],
                Choices = context.ParseResult.GetValue(choices) ?? [],
                WebResources = context.ParseResult.GetValue(webResources) ?? [],
                Apps = context.ParseResult.GetValue(apps) ?? [],
            };
            var named = request.Tables.Count + request.Choices.Count + request.WebResources.Count + request.Apps.Count;
            var publishAll = context.ParseResult.GetValue(all);
            var preview = context.ParseResult.GetValue(dryRun);
            if (publishAll && named > 0)
            {
                throw new InputException("--all publishes everything: leave out --table, --choice, --web-resource and --app.");
            }

            if (publishAll && preview)
            {
                throw new InputException("--dry-run lists the drafts of named tables and web resources; it does not work with --all.");
            }

            if (!publishAll && named == 0)
            {
                throw new InputException("Name what to publish with --table, --choice, --web-resource or --app, or publish everything with --all.");
            }

            var service = new PublishService(context.ConnectForChanges(context.RequireTarget(), preview)) { Notice = context.Notice };
            if (publishAll)
            {
                var job = await service.PublishAllAsync(cancellationToken).ConfigureAwait(false);
                context.WriteResult(
                    new
                    {
                        all = true,
                        dryRun = false,
                        tables = Array.Empty<string>(),
                        choices = Array.Empty<string>(),
                        webResources = Array.Empty<string>(),
                        apps = Array.Empty<string>(),
                        systemJobId = (Guid?)job,
                        drafts = (IReadOnlyList<Draft>?)null,
                        draftsCover = DraftService.Kinds,
                    },
                    output => output.WriteLine("Published all customizations."));
                return;
            }

            var result = preview
                ? await service.PreviewAsync(request, cancellationToken).ConfigureAwait(false)
                : await service.PublishAsync(request, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new
                {
                    all = false,
                    dryRun = preview,
                    result.Tables,
                    result.Choices,
                    result.WebResources,
                    result.Apps,
                    systemJobId = (Guid?)null,
                    drafts = (IReadOnlyList<Draft>?)result.Drafts,
                    draftsCover = DraftService.Kinds,
                },
                output => WriteText(output, result, preview));
        });
        return command;
    }

    private static Option<string[]> Names(string name, string description, string helpName) => new(name)
    {
        Description = description,
        HelpName = helpName,
        Arity = ArgumentArity.ZeroOrMore,
        AllowMultipleArgumentsPerToken = false,
    };

    private static void WriteText(TextWriter output, PublishResult result, bool preview)
    {
        output.WriteLine(preview ? $"Would publish {Describe(result)}." : $"Published {Describe(result)}.");
        if (result.Drafts.Count == 0)
        {
            output.WriteLine(preview
                ? "No drafts of forms, views, charts or web resources would go live."
                : "No drafts of forms, views, charts or web resources went live.");
        }
        else
        {
            output.WriteLine(preview ? "Drafts that would go live:" : "Drafts that went live:");
            var table = new TextTable("KIND", "TABLE", "NAME", "ID", "CHANGED");
            foreach (var draft in result.Drafts)
            {
                table.Add(Kind(draft.Kind), draft.Table, draft.Name, draft.Id.ToString(), string.Join(", ", draft.Changed));
            }

            table.Write(output);
        }

        if (result.Tables.Count + result.Choices.Count + result.Apps.Count > 0)
        {
            output.WriteLine("Drafts of columns, table properties, the ribbon, choices and apps are not listed.");
        }
    }

    private static string Kind(DraftKind kind) => kind switch
    {
        DraftKind.Form => "form",
        DraftKind.View => "view",
        DraftKind.Chart => "chart",
        _ => "web resource",
    };

    private static string Describe(PublishResult result)
    {
        var items = result.Tables.Select(t => $"table '{t}'")
            .Concat(result.Choices.Select(c => $"choice '{c}'"))
            .Concat(result.WebResources.Select(w => $"web resource '{w}'"))
            .Concat(result.Apps.Select(a => $"app '{a}'"))
            .ToList();
        return items.Count == 1 ? items[0] : $"{string.Join(", ", items[..^1])} and {items[^1]}";
    }
}
