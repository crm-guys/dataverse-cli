using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv webresource</c> commands.</summary>
internal static class WebResourceCommands
{
    /// <summary>Creates <c>dv webresource</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("webresource", "Deploy web resources with their language files.")
        {
            Deploy(globals, services),
            Init(globals, services),
        };

    private static Command Deploy(GlobalOptions globals, IServiceProvider services)
    {
        var path = new Argument<string?>("path")
        {
            Description = $"A folder with web resources, or a file in the format of {WebResourceConfig.FileName}. "
                + $"Defaults to {WebResourceConfig.FileName} in the working directory; a folder that holds one is deployed by it too.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var solution = new Option<string?>("--solution")
        {
            Description = $"The unmanaged solution of the web resources. Defaults to the one in {WebResourceConfig.FileName}, then to the profile's solution.",
            HelpName = "unique-name",
        };
        var namePrefix = NamePrefix();
        var prune = new Option<bool>("--prune")
        {
            Description = "Delete the unmanaged web resources of the solution that are not among the files, from the whole environment.",
        };
        var overwriteDraft = new Option<bool>("--overwrite-draft")
        {
            Description = "Replace unpublished changes to the content of a web resource, possibly someone else's work.",
        };
        var dryRun = new Option<bool>("--dry-run") { Description = "Show what would change, and change nothing." };
        var command = new Command(
            "deploy",
            "Upload the web resources that changed, add all of them to a solution and publish the changes. "
                + "Language files (RESX) are linked to the script that uses them. "
                + "The name of a file in a folder is its path below the folder; account.1031.resx next to account.js is a language file of that script.")
        {
            path, solution, namePrefix, prune, overwriteDraft, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var target = context.RequireTarget();
            var source = WebResourceSource.Read(
                context.ParseResult.GetValue(path), context.ParseResult.GetValue(namePrefix), context.Get<CliSettings>().WorkingDirectory);
            NoticeSkipped(context, source);
            var solutionName = context.ParseResult.GetValue(solution) ?? source.Solution ?? context.RequireSolution(target, solution);
            var preview = context.ParseResult.GetValue(dryRun);
            var options = new WebResourceDeployOptions(context.ParseResult.GetValue(prune), context.ParseResult.GetValue(overwriteDraft));
            var service = new WebResourceDeployService(context.Connect(target), context.Notice);
            var result = preview
                ? await service.PreviewAsync(source, solutionName, options, cancellationToken).ConfigureAwait(false)
                : await service.DeployAsync(source, solutionName, options, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { source = source.Path, result.Solution, dryRun = preview, result.Changes, result.Unchanged, result.Kept },
                output => WriteDeployment(output, result, preview));
        });
        return command;
    }

    private static Command Init(GlobalOptions globals, IServiceProvider services)
    {
        var folder = new Argument<string?>("folder")
        {
            Description = "A folder whose web resources are listed in the file. Without it, the file gets one entry as an example.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var solution = new Option<string?>("--solution")
        {
            Description = "The unmanaged solution to write into the file. Defaults to the profile's solution, if there is one.",
            HelpName = "unique-name",
        };
        var namePrefix = NamePrefix();
        var force = new Option<bool>("--force") { Description = $"Replace an existing {WebResourceConfig.FileName}." };
        var command = new Command(
            "init",
            $"Create {WebResourceConfig.FileName} in the working directory, which lists the files 'dv webresource deploy' deploys. "
                + "A project whose folder holds only what is deployed can do without it. Needs no sign-in.")
        {
            folder, solution, namePrefix, force,
        };
        command.SetHandler(globals, services, context =>
        {
            var directory = context.Get<CliSettings>().WorkingDirectory;
            var prefix = context.ParseResult.GetValue(namePrefix);
            var solutionName = context.ParseResult.GetValue(solution) ?? context.ResolveProfile()?.Profile.Solution?.UniqueName;
            WebResourceSource? source = null;
            if (context.ParseResult.GetValue(folder) is { } path)
            {
                source = WebResourceFolder.Read(Path.GetFullPath(path, directory), prefix);
                NoticeSkipped(context, source);
            }
            else if (prefix is not null)
            {
                throw new InputException("--name-prefix works only with a folder.");
            }

            var file = WebResourceConfig.Create(directory, solutionName, source, context.ParseResult.GetValue(force));
            context.WriteResult(
                new { path = file, solution = solutionName, files = source?.Files.Count ?? 0 },
                output =>
                {
                    output.WriteLine(source is null
                        ? $"Created {file} with an example entry. Replace it with your own files."
                        : $"Created {file} with {Count(source.Files.Count, "file")}.");
                    if (solutionName is null)
                    {
                        output.WriteLine("It names no solution: add \"solution\", or pass --solution when you deploy.");
                    }
                });
        });
        return command;
    }

    private static Option<string?> NamePrefix() => new("--name-prefix")
    {
        Description = "What the names of the files in a folder start with, such as cts_/ for a folder that does not hold a folder 'cts_' itself.",
        HelpName = "prefix",
    };

    private static void NoticeSkipped(CommandContext context, WebResourceSource source)
    {
        if (source.Skipped.Count > 0)
        {
            var extensions = source.Skipped.Select(p => Path.GetExtension(p).ToLowerInvariant()).Select(e => e.Length == 0 ? "no extension" : e).Distinct().Order();
            context.Notice($"Left out {Count(source.Skipped.Count, "file")} of the folder ({string.Join(", ", extensions)}).");
        }
    }

    private static void WriteDeployment(TextWriter output, WebResourceDeployment result, bool preview)
    {
        var where = $"in solution '{result.Solution}'";
        if (result.Changes.Count == 0)
        {
            output.WriteLine($"Nothing to change {where}: {Count(result.Unchanged, "web resource")} up to date.");
        }
        else
        {
            output.WriteLine($"{(preview ? "Would make" : "Made")} {Count(result.Changes.Count, "change")} {where}; {result.Unchanged} up to date:");
            var table = new TextTable("ACTION", "NAME", "CHANGED");
            foreach (var change in result.Changes)
            {
                table.Add(Action(change.Action), change.Name, string.Join(", ", change.Changed));
            }

            table.Write(output);
        }

        if (result.Kept.Count > 0)
        {
            output.WriteLine("Left in the solution, although not among the files:");
            var table = new TextTable("NAME", "REASON");
            foreach (var kept in result.Kept)
            {
                table.Add(kept.Name, kept.Reason == KeptWebResourceReason.Managed ? "belongs to a managed solution" : "only --prune deletes");
            }

            table.Write(output);
        }
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

    private static string Action(WebResourceAction action) => action switch
    {
        WebResourceAction.AddToSolution => "add to solution",
        _ => action.ToString().ToLowerInvariant(),
    };
}
