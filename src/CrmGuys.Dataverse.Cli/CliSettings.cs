using CrmGuys.Dataverse.Core;

namespace CrmGuys.Dataverse.Cli;

/// <summary>What a <c>dv</c> run takes from the process it runs in.</summary>
/// <param name="Home">The dv home with profiles and other per-user state.</param>
/// <param name="WorkingDirectory">The absolute path of the current directory.</param>
/// <param name="GetEnvironmentVariable">Reads an environment variable; returns <see langword="null"/> when it is not set.</param>
internal sealed record CliSettings(DvHome Home, string WorkingDirectory, Func<string, string?> GetEnvironmentVariable)
{
    /// <summary>Creates the settings of the current process and user.</summary>
    /// <returns>The settings.</returns>
    internal static CliSettings FromProcess() =>
        new(DvHome.ForCurrentUser, Directory.GetCurrentDirectory(), Environment.GetEnvironmentVariable);
}
