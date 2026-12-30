using System.CommandLine;
using CrmGuys.Dataverse.Core.Plugins;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv plugin</c> commands.</summary>
internal static class PluginCommands
{
    /// <summary>Creates <c>dv plugin</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("plugin", "Deploy plugin assemblies and list what is registered.")
        {
            Deploy(globals, services),
            List(globals, services),
        };

    private static Command Deploy(GlobalOptions globals, IServiceProvider services)
    {
        var path = new Argument<string>("assembly")
        {
            Description = "The path of the plugin DLL in the build output, with its dependencies in the same folder. The Dataverse SDK can be missing there.",
        };
        var solution = new Option<string?>("--solution")
        {
            Description = "The unmanaged solution of the assembly, its steps and custom APIs. Defaults to the profile's solution.",
            HelpName = "unique-name",
        };
        var mode = new Option<PluginDeployMode>("--mode")
        {
            Description = "sync creates, changes and deletes, so that the environment matches the assembly. "
                + "add keeps what the assembly no longer declares. delete only removes that and uploads nothing. Defaults to sync.",
            HelpName = "sync|add|delete",
            DefaultValueFactory = _ => PluginDeployMode.Sync,
            CustomParser = result =>
            {
                switch (result.Tokens.Count == 0 ? "sync" : result.Tokens[0].Value.ToLowerInvariant())
                {
                    case "sync":
                        return PluginDeployMode.Sync;
                    case "add":
                        return PluginDeployMode.Add;
                    case "delete":
                        return PluginDeployMode.Delete;
                    default:
                        result.AddError($"'{result.Tokens[0].Value}' is not a mode: use sync, add or delete.");
                        return default;
                }
            },
        };
        var dryRun = new Option<bool>("--dry-run") { Description = "Show what would change, and change nothing." };
        var command = new Command(
            "deploy",
            "Register a plugin assembly with the steps, images and custom APIs its classes declare, in the formats of Daxif and XrmPluginCore. "
                + "All changes are made in one transaction. "
                + "To read the declarations, dv loads the assembly and creates its plugin classes, so deploy only assemblies you trust.")
        {
            path, solution, mode, dryRun,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var target = context.RequireTarget();
            var solutionName = context.RequireSolution(target, solution);
            var assembly = PluginAssemblyReader.Read(context.ParseResult.GetRequiredValue(path));
            var preview = context.ParseResult.GetValue(dryRun);
            var selected = context.ParseResult.GetValue(mode);
            var service = new PluginDeployService(context.ConnectForChanges(target, preview)) { Notice = context.Notice };
            var result = preview
                ? await service.PreviewAsync(assembly, solutionName, selected, cancellationToken).ConfigureAwait(false)
                : await service.DeployAsync(assembly, solutionName, selected, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { result.Assembly, result.Version, result.Solution, result.Mode, dryRun = preview, result.Changes, result.Kept },
                output => WriteDeployment(output, result, preview));
        });
        return command;
    }

    private static Command List(GlobalOptions globals, IServiceProvider services)
    {
        var name = new Option<string?>("--assembly")
        {
            Description = "The name of one assembly, also a managed one. Without it, all unmanaged assemblies are listed.",
            HelpName = "name",
        };
        var command = new Command("list", "List registered plugin assemblies with their classes, steps, images and custom APIs.") { name };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var service = new PluginRegistrationService(context.Connect(context.RequireTarget()));
            var assemblies = await service.ListAsync(context.ParseResult.GetValue(name), cancellationToken).ConfigureAwait(false);
            context.WriteResult(assemblies.Select(ToJson).ToList(), output => WriteAssemblies(output, assemblies));
        });
        return command;
    }

    private static object ToJson(RegisteredAssembly assembly) => new
    {
        assembly.Id,
        assembly.Name,
        assembly.Version,
        assembly.IsManaged,
        types = assembly.Types,
        steps = assembly.Steps.Select(s => new
        {
            s.Id,
            s.Step.Name,
            s.Step.TypeName,
            s.Step.Message,
            s.Step.Table,
            s.Step.Stage,
            s.Step.IsAsync,
            s.Step.Rank,
            s.Step.Deployment,
            s.Step.FilterColumns,
            s.Step.RunAsUser,
            s.Step.DeleteJobOnSuccess,
            s.IsEnabled,
            s.IsManaged,
            images = s.Images.Select(i => new { i.Id, i.Image.Name, i.Image.Alias, i.Image.Kind, i.Image.Columns }),
        }),
        customApis = assembly.CustomApis.Select(a => new
        {
            a.Id,
            a.Api.UniqueName,
            a.Api.DisplayName,
            a.TypeName,
            a.Api.IsFunction,
            a.Api.BindingType,
            a.Api.BoundTable,
            a.IsManaged,
            requestParameters = a.Api.RequestParameters,
            responseProperties = a.Api.ResponseProperties,
        }),
    };

    private static void WriteDeployment(TextWriter output, PluginDeployment result, bool preview)
    {
        var where = $"assembly '{result.Assembly}' {result.Version} in solution '{result.Solution}'";
        if (result.Changes.Count == 0)
        {
            output.WriteLine($"Nothing to change for {where}.");
        }
        else
        {
            output.WriteLine(preview ? $"Would make {Count(result.Changes.Count)} for {where}:" : $"Made {Count(result.Changes.Count)} for {where}:");
            var table = new TextTable("ACTION", "KIND", "NAME", "CHANGED");
            foreach (var change in result.Changes)
            {
                table.Add(Action(change.Action), Kind(change.Kind), change.Name, string.Join(", ", change.Changed));
            }

            table.Write(output);
        }

        if (result.Kept.Count > 0)
        {
            output.WriteLine("Left as registered, although it differs from the assembly:");
            var table = new TextTable("KIND", "NAME", "REASON");
            foreach (var kept in result.Kept)
            {
                table.Add(Kind(kept.Kind), kept.Name, Reason(kept.Reason));
            }

            table.Write(output);
        }
    }

    private static void WriteAssemblies(TextWriter output, IReadOnlyList<RegisteredAssembly> assemblies)
    {
        if (assemblies.Count == 0)
        {
            output.WriteLine("No plugin assemblies.");
        }

        foreach (var assembly in assemblies)
        {
            output.WriteLine($"{assembly.Name} {assembly.Version}{(assembly.IsManaged ? " (managed)" : string.Empty)}: "
                + $"{assembly.Types.Count} types, {assembly.Steps.Count} steps, {assembly.CustomApis.Count} custom APIs");
            foreach (var step in assembly.Steps)
            {
                output.WriteLine($"  step        {step.Step.Name}{(step.IsEnabled ? string.Empty : " (disabled)")}");
            }

            foreach (var api in assembly.CustomApis)
            {
                output.WriteLine($"  custom API  {api.Api.UniqueName} ({api.TypeName})");
            }
        }
    }

    private static string Count(int changes) => changes == 1 ? "1 change" : $"{changes} changes";

    private static string Action(PluginAction action) => action switch
    {
        PluginAction.AddToSolution => "add to solution",
        _ => action.ToString().ToLowerInvariant(),
    };

    private static string Kind(PluginPart kind) => kind switch
    {
        PluginPart.CustomApi => "custom API",
        PluginPart.RequestParameter => "request parameter",
        PluginPart.ResponseProperty => "response property",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static string Reason(KeptReason reason) => reason switch
    {
        KeptReason.AddMode => "mode add deletes nothing",
        KeptReason.Managed => "belongs to a managed solution",
        KeptReason.OutsideSolution => "not in the solution",
        _ => "its class declares no registrations dv can read",
    };
}
