using System.CommandLine;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv status</c> command.</summary>
internal static class StatusCommand
{
    /// <summary>Creates <c>dv status</c>.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services)
    {
        var command = new Command("status", "Show the profile in use, where it was selected, and its environment, publisher and solution.");
        command.SetHandler(globals, services, context =>
        {
            var resolved = context.RequireProfile();
            var profile = resolved.Profile;
            context.WriteResult(
                new { profile, source = resolved.Source, localFile = resolved.LocalFilePath },
                output =>
                {
                    var publisher = profile.Publisher is { } p ? $"{p.UniqueName} (prefix {p.Prefix})" : "(none)";
                    output.WriteLine($"Profile:      {profile.Name} (selected by {resolved.SourceDescription})");
                    output.WriteLine($"Environment:  {profile.Environment}");
                    output.WriteLine($"Publisher:    {publisher}");
                    output.WriteLine($"Solution:     {profile.Solution?.UniqueName ?? "(none)"}");
                });
        });
        return command;
    }
}
