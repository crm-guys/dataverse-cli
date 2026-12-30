using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.WebApi;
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
    internal ResolvedProfile? ResolveProfile() => Get<ProfileResolver>().Resolve(Selection());

    /// <summary>
    /// Resolves the profile and fails when nothing selects one, or when environment variables
    /// configure the run without a profile.
    /// </summary>
    /// <returns>The resolved profile.</returns>
    /// <exception cref="ProfileException">No profile is selected, or resolving it failed.</exception>
    /// <exception cref="ConfigurationException"><c>DV_ENVIRONMENT_URL</c> configures the run without a profile.</exception>
    internal ResolvedProfile RequireProfile()
    {
        if (Get<ConnectionTargetResolver>().UsesEnvironmentVariables)
        {
            throw new ConfigurationException(
                $"This command works on a profile, but {EnvironmentVariables.EnvironmentUrl} configures this run without one.",
                [EnvironmentVariables.EnvironmentUrl]);
        }

        return ResolveProfile() ?? throw NoProfile();
    }

    /// <summary>Resolves what the run connects to: a profile, or the environment variables of a run without one.</summary>
    /// <returns>The target.</returns>
    /// <exception cref="ProfileException">No profile is selected, or resolving it failed.</exception>
    /// <exception cref="ConfigurationException">The environment variables of a run without a profile are incomplete or invalid.</exception>
    internal ConnectionTarget RequireTarget() => Get<ConnectionTargetResolver>().Resolve(Selection()) ?? throw NoProfile();

    /// <summary>Creates a Web API client for a target. It never opens the browser.</summary>
    /// <param name="target">The target.</param>
    /// <returns>The client, keeping server affinity under the target's scope.</returns>
    /// <exception cref="AuthenticationException">The profile has not signed in, or has signed out.</exception>
    /// <exception cref="ConfigurationException">A client secret run has no <c>DV_CLIENT_SECRET</c>.</exception>
    internal DataverseClient Connect(ConnectionTarget target)
    {
        var credential = Get<AuthenticationService>().CreateCredential(target);
        return Get<DataverseClientFactory>().Create(new DataverseConnection(target.Environment, credential, target.AffinityScope)
        {
            ReadOnlyProfile = target.Profile is { Profile.ReadOnly: true } ? target.ProfileName : null,
        });
    }

    /// <summary>
    /// Creates a Web API client for a command that changes the environment, and fails before any
    /// request when the profile is read-only.
    /// </summary>
    /// <param name="target">The target.</param>
    /// <param name="preview">Whether the command only shows what would change, which a read-only profile allows.</param>
    /// <returns>The client, keeping server affinity under the target's scope.</returns>
    /// <exception cref="ReadOnlyProfileException">The profile is read-only.</exception>
    /// <exception cref="AuthenticationException">The profile has not signed in, or has signed out.</exception>
    /// <exception cref="ConfigurationException">A client secret run has no <c>DV_CLIENT_SECRET</c>.</exception>
    internal DataverseClient ConnectForChanges(ConnectionTarget target, bool preview = false) =>
        !preview && target.Profile is { Profile: { ReadOnly: true } profile }
            ? throw new ReadOnlyProfileException(profile.Name, target.Environment)
            : Connect(target);

    /// <summary>
    /// Reads where new components go: the solution named by <paramref name="solution"/> or the
    /// profile's solution, its publisher, and the languages of the environment, with the label
    /// language named by <paramref name="language"/> or the profile's language.
    /// </summary>
    /// <param name="target">The target of the run.</param>
    /// <param name="client">The client of the target.</param>
    /// <param name="solution">The <c>--solution</c> option.</param>
    /// <param name="language">The <c>--language</c> option.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The schema context.</returns>
    /// <exception cref="InputException">No solution is given, the solution is managed, or the language is not provisioned.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    internal Task<SchemaContext> LoadSchemaContextAsync(
        ConnectionTarget target,
        DataverseClient client,
        Option<string?> solution,
        Option<int?> language,
        CancellationToken cancellationToken) =>
        SchemaContext.LoadAsync(client, RequireSolution(target, solution), ParseResult.GetValue(language) ?? target.Profile?.Profile.Language, cancellationToken);

    /// <summary>Gets the solution named by <paramref name="solution"/>, or the profile's solution.</summary>
    /// <param name="target">The target of the run.</param>
    /// <param name="solution">The <c>--solution</c> option.</param>
    /// <returns>The unique name of the solution.</returns>
    /// <exception cref="InputException">Neither names a solution.</exception>
    internal string RequireSolution(ConnectionTarget target, Option<string?> solution) =>
        ParseResult.GetValue(solution) ?? target.Profile?.Profile.Solution?.UniqueName
            ?? throw new InputException(target.ProfileName is { } name
                ? $"Profile '{name}' has no solution: pass --solution, or select one with 'dv solution select'."
                : "Pass --solution: a run without a profile has no default solution.");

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

    private static ProfileException NoProfile() => new(
        "No profile is selected. Create one with 'dv profile create <name> --environment <url>', "
        + "or select one with --profile, DV_PROFILE or 'dv profile use'. "
        + $"A pipeline can do without a profile by setting {EnvironmentVariables.EnvironmentUrl}, {EnvironmentVariables.TenantId}, "
        + $"{EnvironmentVariables.ClientId} and {EnvironmentVariables.ClientSecret}.");

    private ProfileSelection Selection()
    {
        var settings = Get<CliSettings>();
        return new ProfileSelection(
            ParseResult.GetValue(_globals.Profile),
            settings.GetEnvironmentVariable(ProfileResolver.EnvironmentVariable),
            settings.WorkingDirectory);
    }
}
