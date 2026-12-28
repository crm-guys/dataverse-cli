using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.TypeScript;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv typescript</c> commands.</summary>
internal static class TypeScriptCommands
{
    /// <summary>Creates <c>dv typescript</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("typescript", "Generate TypeScript declarations for tables, forms and choices.")
        {
            Generate(globals, services),
            Init(globals, services),
        };

    private static Command Generate(GlobalOptions globals, IServiceProvider services)
    {
        var path = new Argument<string?>("path")
        {
            Description = $"The {DvSyncFile.Name} with the settings, or the folder that holds it. Defaults to the working directory.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var output = new Option<string?>("--output")
        {
            Description = $"The folder for the declarations, instead of the one in {DvSyncFile.Name}. Defaults to {TypeScriptSettings.DefaultOutput}.",
            HelpName = "folder",
        };
        var solutions = Names("--solution", $"A solution whose tables are generated. Repeat for more. Replaces the solutions and tables in {DvSyncFile.Name}.", "unique-name");
        var tables = Names("--table", $"A table to generate. Repeat for more. Replaces the solutions and tables in {DvSyncFile.Name}.", "logical-name");
        var language = new Option<int?>("--language")
        {
            Description = "The language code (LCID) of form names and choice labels, such as 1031. Defaults to the base language of the environment, not to yours. "
                + "Texts without a translation come in the base language.",
            HelpName = "lcid",
        };
        var dryRun = new Option<bool>("--dry-run") { Description = "Show which files would change, and change none." };
        var command = new Command(
            "generate",
            "Generate declarations with the folders, files and type names of XrmDefinitelyTyped, for Web API 9.2. "
                + "Also writes XrmQuery and a base class for form scripts, when the settings name folders for them. "
                + $"The settings are in the section 'typescript' of {DvSyncFile.Name}. "
                + "In the output folder, the folders Form, Web and _internal belong to dv: declarations in them that are no longer generated are deleted.")
        {
            path, output, solutions, tables, language, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var target = context.RequireTarget();
            var directory = context.Get<CliSettings>().WorkingDirectory;
            var settings = TypeScriptSettings.Read(context.ParseResult.GetValue(path), directory);
            var givenSolutions = context.ParseResult.GetValue(solutions) ?? [];
            var givenTables = context.ParseResult.GetValue(tables) ?? [];
            if (givenSolutions.Length + givenTables.Length > 0)
            {
                settings = settings with { Solutions = givenSolutions, Tables = givenTables };
            }

            settings = settings with
            {
                Output = context.ParseResult.GetValue(output) is { } folder ? Path.GetFullPath(folder, directory) : settings.Output,
                Language = context.ParseResult.GetValue(language) ?? settings.Language,
            };
            var preview = context.ParseResult.GetValue(dryRun);
            var result = await new TypeScriptService(context.Connect(target)).GenerateAsync(settings, preview, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { result.Output, result.Language, result.Tables, dryRun = preview, result.Created, result.Updated, result.Deleted, result.Unchanged },
                writer => WriteText(writer, result, preview));
        });
        return command;
    }

    private static Command Init(GlobalOptions globals, IServiceProvider services)
    {
        var solution = new Option<string?>("--solution")
        {
            Description = "The solution whose tables are generated. Defaults to the profile's solution, if there is one.",
            HelpName = "unique-name",
        };
        var language = new Option<int?>("--language") { Description = "The language code (LCID) of form names and choice labels, such as 1031.", HelpName = "lcid" };
        var command = new Command(
            "init",
            $"Add the settings for the declarations to {DvSyncFile.Name} in the working directory, or create the file with them. Needs no sign-in.")
        {
            solution, language,
        };
        command.SetHandler(globals, services, context =>
        {
            var profile = context.ResolveProfile()?.Profile;
            var file = TypeScriptSettings.AddTo(
                context.Get<CliSettings>().WorkingDirectory,
                context.ParseResult.GetValue(solution) ?? profile?.Solution?.UniqueName,
                context.ParseResult.GetValue(language) ?? profile?.Language);
            context.WriteResult(
                new { path = file },
                writer =>
                {
                    writer.WriteLine($"Added the section 'typescript' to {file}. Check the solutions and tables in it, then run 'dv typescript generate'.");
                    writer.WriteLine("Add \"jslib\" with a folder for XrmQuery, and \"tslib\" with one for the base class for form scripts, to get these too.");
                });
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

    private static void WriteText(TextWriter writer, TypeScriptResult result, bool preview)
    {
        writer.WriteLine($"Declarations for {result.Tables} tables in language {result.Language}, in {result.Output}:");
        writer.WriteLine($"{(preview ? "Would create" : "Created")} {result.Created.Count}, {(preview ? "change" : "changed")} {result.Updated.Count} "
            + $"and {(preview ? "delete" : "deleted")} {result.Deleted.Count} files; {result.Unchanged} are up to date.");
        if (!preview)
        {
            return;
        }

        foreach (var (action, files) in new[] { ("create", result.Created), ("change", result.Updated), ("delete", result.Deleted) })
        {
            foreach (var file in files)
            {
                writer.WriteLine($"  {action}  {file}");
            }
        }
    }
}
