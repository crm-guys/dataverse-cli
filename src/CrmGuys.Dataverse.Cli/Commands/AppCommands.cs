using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Apps;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv app</c> commands.</summary>
internal static class AppCommands
{
    /// <summary>Creates <c>dv app</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("app", "Add views and forms to model-driven apps, and manage their site maps.")
        {
            AddComponent(globals, services),
            SiteMapCommands.Create(globals, services),
        };

    /// <summary>Creates the option that names an app.</summary>
    /// <returns>The option.</returns>
    internal static Option<string> App() => new("--app")
    {
        Description = "The unique name of the app, such as cts_sales.",
        HelpName = "unique-name",
        Required = true,
    };

    private static Command AddComponent(GlobalOptions globals, IServiceProvider services)
    {
        var app = App();
        var views = Ids("--view", "The ID of a system view (savedqueryid). Repeat for more views.");
        var forms = Ids("--form", "The ID of a form or dashboard (formid). Repeat for more forms.");
        var dryRun = new Option<bool>("--dry-run") { Description = "Show what would change, and change nothing." };
        var command = new Command(
            "add-component",
            "Add existing views and forms to a model-driven app. What the app holds already is left as it is. "
                + "An app that selects no views of a table shows all of them; the first one added hides the others, which the result lists. The same goes for forms. "
                + "The change is saved as a draft; publish the app to take it live.")
        {
            app, views, forms, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var viewIds = context.ParseResult.GetValue(views) ?? [];
            var formIds = context.ParseResult.GetValue(forms) ?? [];
            if (viewIds.Length + formIds.Length == 0)
            {
                throw new InputException("Name what to add with --view or --form.");
            }

            var preview = context.ParseResult.GetValue(dryRun);
            var service = new AppService(context.ConnectForChanges(context.RequireTarget(), preview)) { Notice = context.Notice };
            var change = await service.AddComponentsAsync(context.ParseResult.GetRequiredValue(app), viewIds, formIds, preview, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { change.App, dryRun = preview, change.Added, change.Unchanged, change.Hidden, change.MissingTables },
                output => WriteText(output, change, preview));
        });
        return command;
    }

    private static Option<Guid[]> Ids(string name, string description) => new(name)
    {
        Description = description,
        HelpName = "id",
        Arity = ArgumentArity.ZeroOrMore,
        AllowMultipleArgumentsPerToken = false,
        CustomParser = result =>
        {
            var ids = new List<Guid>();
            foreach (var token in result.Tokens)
            {
                if (Guid.TryParse(token.Value, out var id))
                {
                    ids.Add(id);
                }
                else
                {
                    result.AddError($"'{token.Value}' is not an ID: {name} takes the ID, not the name.");
                }
            }

            return [.. ids];
        },
    };

    private static void WriteText(TextWriter output, AppChange change, bool preview)
    {
        var app = change.App.UniqueName;
        foreach (var component in change.Unchanged)
        {
            output.WriteLine($"App '{app}' holds {Describe(component)} already; left it unchanged.");
        }

        foreach (var component in change.Added)
        {
            output.WriteLine($"{(preview ? "Would add" : "Added")} {Describe(component)} to app '{app}'.");
        }

        foreach (var table in change.MissingTables)
        {
            output.WriteLine($"App '{app}' does not hold table '{table}' itself. Add it with: dv app sitemap add-subarea --app {app} --table {table} --group <id>");
        }

        if (change.Hidden.Count > 0)
        {
            output.WriteLine("The app showed all views or forms of a type because it selected none. Once published, it shows only the selected ones, and no longer these:");
            var hidden = new TextTable("KIND", "TABLE", "NAME", "ID");
            foreach (var component in change.Hidden)
            {
                hidden.Add(Kind(component), component.Table, component.Name, component.Id.ToString());
            }

            hidden.Write(output);
            output.WriteLine("To keep one of them, add it too.");
        }

        if (change.Added.Count > 0 && !preview)
        {
            output.WriteLine($"Saved as a draft. Take it live with: dv publish --app {app}");
        }
    }

    private static string Kind(AppComponent component) => component.Kind == AppComponentKind.View ? "view" : "form";

    private static string Describe(AppComponent component) =>
        component.Table is null ? $"dashboard '{component.Name}'" : $"{Kind(component)} '{component.Name}' of table '{component.Table}'";
}
