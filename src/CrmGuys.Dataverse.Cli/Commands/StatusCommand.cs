using System.CommandLine;
using System.Globalization;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;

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
        var command = new Command(
            "status",
            "Show the profile in use, where it was selected, and its environment, publisher, solution and sign-in, and whether it is read-only. Works offline.");
        command.SetHandler(globals, services, context =>
        {
            var target = context.RequireTarget();
            var resolved = target.Profile;
            object source = resolved is null ? "environmentVariables" : resolved.Source;
            context.WriteResult(
                new { profile = resolved?.Profile, source, localFile = resolved?.LocalFilePath, environment = target.Environment },
                output =>
                {
                    if (resolved is null)
                    {
                        output.WriteLine($"Profile:      (none; {EnvironmentVariables.EnvironmentUrl} configures this run)");
                        output.WriteLine($"Environment:  {target.Environment}");
                        output.WriteLine($"Sign-in:      client secret, app {target.Auth!.ClientId}");
                        return;
                    }

                    var profile = resolved.Profile;
                    var publisher = profile.Publisher is { } p ? $"{p.UniqueName} (prefix {p.Prefix})" : "(none)";
                    output.WriteLine($"Profile:      {profile.Name} (selected by {resolved.SourceDescription})");
                    output.WriteLine($"Environment:  {profile.Environment}");
                    output.WriteLine($"Read-only:    {(profile.ReadOnly ? "yes, commands that change the environment fail" : "no")}");
                    output.WriteLine($"Publisher:    {publisher}");
                    output.WriteLine($"Solution:     {profile.Solution?.UniqueName ?? "(none)"}");
                    output.WriteLine($"Language:     {profile.Language?.ToString(CultureInfo.InvariantCulture) ?? "(the environment's base language)"}");
                    output.WriteLine($"Sign-in:      {SignIn(profile.Auth)}");
                });
        });
        return command;
    }

    private static string SignIn(ProfileAuth? auth) => auth switch
    {
        null => "(not signed in yet; see 'dv auth login')",
        { Mode: AuthMode.ClientSecret } => $"client secret, app {auth.ClientId}",
        { Mode: AuthMode.ServiceConnection } => $"service connection, app {auth.ClientId}",
        { Account: { } account } => $"{PersonMode(auth)}, {account.Username} (app {App(auth.ClientId)})",
        _ => $"{PersonMode(auth)}, signed out (app {App(auth.ClientId)})",
    };

    private static string PersonMode(ProfileAuth auth) => auth.Mode == AuthMode.Broker ? "broker" : "interactive";

    private static string App(Guid clientId) => ClientIds.AliasOf(clientId) ?? clientId.ToString();
}
