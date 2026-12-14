using System.CommandLine;

namespace CrmGuys.Dataverse.Cli;

/// <summary>The options every command accepts.</summary>
internal sealed class GlobalOptions
{
    /// <summary>Gets the option that selects a profile, overriding every other way of selecting one.</summary>
    internal Option<string?> Profile { get; } = new("--profile")
    {
        Description = "The profile to use; overrides DV_PROFILE, .dvprofile and the default profile.",
        HelpName = "name",
        Recursive = true,
    };

    /// <summary>Gets the option that switches the output to one JSON document on standard output.</summary>
    internal Option<bool> Json { get; } = new("--json")
    {
        Description = "Write the result as one JSON document to standard output; messages go to standard error.",
        Recursive = true,
    };

    /// <summary>Adds the options to the root command, from where they apply to every subcommand.</summary>
    /// <param name="root">The root command.</param>
    internal void AddTo(RootCommand root)
    {
        root.Options.Add(Profile);
        root.Options.Add(Json);
    }
}
