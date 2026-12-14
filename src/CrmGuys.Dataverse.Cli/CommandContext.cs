using System.CommandLine;
using CrmGuys.Dataverse.Core.Profiles;
using Microsoft.Extensions.DependencyInjection;

namespace CrmGuys.Dataverse.Cli;

/// <summary>
/// What a running command needs: parsed values, services, and output that follows the
/// <c>--json</c> contract.
/// </summary>
internal sealed class CommandContext
{
    private readonly GlobalOptions _globals;

    /// <summary>Creates the context of one command invocation.</summary>
    /// <param name="parseResult">The parsed command line.</param>
    /// <param name="globals">The global options of the command tree.</param>
    /// <param name="services">The services of the run.</param>
    internal CommandContext(ParseResult parseResult, GlobalOptions globals, IServiceProvider services)
    {
        ParseResult = parseResult;
        _globals = globals;
        Services = services;
    }

    /// <summary>Gets the parsed command line.</summary>
    internal ParseResult ParseResult { get; }

    /// <summary>Gets the services of the run.</summary>
    internal IServiceProvider Services { get; }

    /// <summary>Gets a value indicating whether the result is written as JSON.</summary>
    internal bool Json => ParseResult.GetValue(_globals.Json);

    /// <summary>Gets standard output.</summary>
    internal TextWriter Out => ParseResult.InvocationConfiguration.Output;

    /// <summary>Gets standard error, which receives messages for people.</summary>
    internal TextWriter Error => ParseResult.InvocationConfiguration.Error;

    /// <summary>Gets a required service.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The service.</returns>
    internal T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    /// <summary>Resolves the profile from the command line, environment, working directory and default.</summary>
    /// <returns>The resolved profile, or <see langword="null"/> when nothing selects one.</returns>
    /// <exception cref="ProfileException">A source names a profile that does not exist, or the profiles cannot be read.</exception>
    internal ResolvedProfile? ResolveProfile()
    {
        var settings = Get<CliSettings>();
        var selection = new ProfileSelection(
            ParseResult.GetValue(_globals.Profile),
            settings.GetEnvironmentVariable(ProfileResolver.EnvironmentVariable),
            settings.WorkingDirectory);
        return Get<ProfileResolver>().Resolve(selection);
    }

    /// <summary>Resolves the profile and fails when nothing selects one.</summary>
    /// <returns>The resolved profile.</returns>
    /// <exception cref="ProfileException">No profile is selected, or resolving it failed.</exception>
    internal ResolvedProfile RequireProfile() =>
        ResolveProfile() ?? throw new ProfileException(
            "No profile is selected. Create one with 'dv profile create <name> --environment <url>', "
            + "or select one with --profile, DV_PROFILE or 'dv profile use'.");

    /// <summary>Writes the result of the command: JSON or text, depending on <c>--json</c>.</summary>
    /// <param name="document">The JSON result.</param>
    /// <param name="writeText">Writes the result for people to standard output.</param>
    internal void WriteResult(object document, Action<TextWriter> writeText)
    {
        ArgumentNullException.ThrowIfNull(writeText);
        if (Json)
        {
            CliJson.Write(Out, document);
        }
        else
        {
            writeText(Out);
        }
    }

    /// <summary>Writes a message for people to standard error.</summary>
    /// <param name="message">The message.</param>
    internal void Notice(string message) => Error.WriteLine(message);
}
