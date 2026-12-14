using System.CommandLine;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Builds the command tree of the <c>dv</c> tool.</summary>
internal static class CliApp
{
    /// <summary>Creates the root command with every subcommand registered.</summary>
    /// <returns>The root command, ready to parse arguments.</returns>
    internal static RootCommand CreateRootCommand() =>
        new("Command-line tool for Microsoft Dataverse: deploy plugins and web resources, and work with solutions and data.");
}
