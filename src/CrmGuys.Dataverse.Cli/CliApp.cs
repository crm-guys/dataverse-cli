using System.CommandLine;
using CrmGuys.Dataverse.Cli.Commands;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Builds the command tree of the <c>dv</c> tool and runs it.</summary>
internal static class CliApp
{
    /// <summary>
    /// Parses and runs a command line. An invalid command line exits with
    /// <see cref="ExitCodes.Usage"/>; with <c>--json</c> its errors are also written as a JSON
    /// error document.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="services">The services the commands use.</param>
    /// <param name="configuration">Where output goes.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The process exit code.</returns>
    internal static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        InvocationConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var globals = new GlobalOptions();
        var parseResult = CreateRootCommand(services, globals).Parse(args);
        if (parseResult.Errors.Count == 0)
        {
            return await parseResult.InvokeAsync(configuration, cancellationToken).ConfigureAwait(false);
        }

        // a flag has an implicit result even when it is not on the command line
        if (parseResult.GetResult(globals.Json) is not { Implicit: false })
        {
            // prints the errors and the help of the command
            await parseResult.InvokeAsync(configuration, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var message = string.Join('\n', parseResult.Errors.Select(e => e.Message));
            CommandFailure.Usage(message).Write(configuration.Output, configuration.Error, json: true);
        }

        return ExitCodes.Usage;
    }

    private static RootCommand CreateRootCommand(IServiceProvider services, GlobalOptions globals)
    {
        var root = new RootCommand(
            "Command-line tool for Microsoft Dataverse: work with solutions, tables, columns, choices, plugins, web resources, form scripts, model-driven apps and records, and generate TypeScript declarations, from a workstation or a pipeline.")
        {
            InitCommand.Create(globals, services),
            ProfileCommands.Create(globals, services),
            StatusCommand.Create(globals, services),
            AuthCommands.Create(globals, services),
            PublisherCommands.Create(globals, services),
            SolutionCommands.Create(globals, services),
            TableCommands.Create(globals, services),
            ColumnCommands.Create(globals, services),
            ChoiceCommands.Create(globals, services),
            PluginCommands.Create(globals, services),
            WebResourceCommands.Create(globals, services),
            FormCommands.Create(globals, services),
            AppCommands.Create(globals, services),
            TypeScriptCommands.Create(globals, services),
            PublishCommand.Create(globals, services),
            RecordCommands.Create(globals, services),
        };
        globals.AddTo(root);
        return root;
    }
}
