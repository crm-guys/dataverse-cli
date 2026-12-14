using System.CommandLine;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Connects command handlers to System.CommandLine with uniform error handling and exit codes.</summary>
internal static class CommandActions
{
    /// <summary>
    /// Sets the action of a command. The action returns <see cref="ExitCodes.Success"/> when the
    /// handler completes, and reports any exception it throws as a <see cref="CommandFailure"/>.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="globals">The global options of the command tree.</param>
    /// <param name="services">The services of the run.</param>
    /// <param name="handler">Does the work of the command.</param>
    internal static void SetHandler(
        this Command command,
        GlobalOptions globals,
        IServiceProvider services,
        Func<CommandContext, CancellationToken, Task> handler)
    {
        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var context = new CommandContext(parseResult, globals, services);
            try
            {
                await handler(context, cancellationToken).ConfigureAwait(false);
                return ExitCodes.Success;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var failure = CommandFailure.From(ex);
                failure.Write(context.Out, context.Error, context.Json, failure.Unexpected ? ex.ToString() : null);
                return failure.ExitCode;
            }
        });
    }

    /// <summary>Sets the action of a command whose handler does not run asynchronously.</summary>
    /// <param name="command">The command.</param>
    /// <param name="globals">The global options of the command tree.</param>
    /// <param name="services">The services of the run.</param>
    /// <param name="handler">Does the work of the command.</param>
    internal static void SetHandler(this Command command, GlobalOptions globals, IServiceProvider services, Action<CommandContext> handler) =>
        command.SetHandler(globals, services, (context, _) =>
        {
            handler(context);
            return Task.CompletedTask;
        });
}
