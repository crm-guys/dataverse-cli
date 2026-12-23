using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// Decides what a run connects to. When <c>DV_ENVIRONMENT_URL</c> is set, environment variables
/// configure the run completely and no profile is used, so a <c>.dvprofile</c> file committed to a
/// repository does not get in a pipeline's way. Otherwise the profile is resolved as described by
/// <see cref="ProfileResolver"/>.
/// </summary>
public sealed class ConnectionTargetResolver
{
    private readonly ProfileResolver _profiles;
    private readonly EnvironmentVariables _variables;

    /// <summary>Creates the resolver.</summary>
    /// <param name="profiles">Resolves profiles.</param>
    /// <param name="variables">The environment variables of the run.</param>
    public ConnectionTargetResolver(ProfileResolver profiles, EnvironmentVariables variables)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(variables);
        _profiles = profiles;
        _variables = variables;
    }

    /// <summary>Gets a value indicating whether environment variables configure the run instead of a profile.</summary>
    public bool UsesEnvironmentVariables => _variables.Get(EnvironmentVariables.EnvironmentUrl) is not null;

    /// <summary>Resolves the target of the run.</summary>
    /// <param name="selection">What the caller has to select a profile with.</param>
    /// <returns>The target, or <see langword="null"/> when nothing selects a profile and no environment variables configure the run.</returns>
    /// <exception cref="ConfigurationException">
    /// The environment variables of a run without a profile are incomplete or invalid, or a profile
    /// is selected explicitly as well.
    /// </exception>
    /// <exception cref="ProfileException">Resolving the profile failed.</exception>
    public ConnectionTarget? Resolve(ProfileSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!UsesEnvironmentVariables)
        {
            return _profiles.Resolve(selection) is { } profile ? ConnectionTarget.ForProfile(profile) : null;
        }

        if (!string.IsNullOrWhiteSpace(selection.ExplicitName) || !string.IsNullOrWhiteSpace(selection.EnvironmentValue))
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.EnvironmentUrl} configures a run without a profile, so it cannot be combined with selecting a profile by --profile or {ProfileResolver.EnvironmentVariable}.",
                [EnvironmentVariables.EnvironmentUrl]);
        }

        var usesServiceConnection = _variables.Get(EnvironmentVariables.ServiceConnectionId) is not null;
        if (usesServiceConnection && _variables.Get(EnvironmentVariables.ClientSecret) is not null)
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.ClientSecret} and {EnvironmentVariables.ServiceConnectionId} are both set, but a run signs in with only one of them. Remove one.",
                [EnvironmentVariables.ClientSecret, EnvironmentVariables.ServiceConnectionId]);
        }

        string[] required =
        [
            EnvironmentVariables.EnvironmentUrl,
            EnvironmentVariables.TenantId,
            EnvironmentVariables.ClientId,
            usesServiceConnection ? EnvironmentVariables.ServiceConnectionId : EnvironmentVariables.ClientSecret,
        ];
        var missing = required.Where(name => _variables.Get(name) is null).ToArray();
        if (missing.Length > 0)
        {
            throw new ConfigurationException(
                $"A run without a profile needs {string.Join(", ", required)}"
                + (usesServiceConnection ? string.Empty : $" (or {EnvironmentVariables.ServiceConnectionId} instead of the secret in Azure DevOps)")
                + $"; missing: {string.Join(", ", missing)}.",
                missing);
        }

        var url = _variables.Get(EnvironmentVariables.EnvironmentUrl)!;
        if (!EnvironmentUrl.TryParse(url, out var environment))
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.EnvironmentUrl} is not a valid environment URL: expected https://<host>, for example https://contoso.crm4.dynamics.com.",
                [EnvironmentVariables.EnvironmentUrl]);
        }

        if (!Guid.TryParse(_variables.Get(EnvironmentVariables.TenantId), out var tenantId) || tenantId == Guid.Empty)
        {
            throw new ConfigurationException($"{EnvironmentVariables.TenantId} must be a tenant ID (a GUID).", [EnvironmentVariables.TenantId]);
        }

        Guid clientId;
        try
        {
            clientId = ClientIds.ParseOwnApp(_variables.Get(EnvironmentVariables.ClientId)!);
        }
        catch (InputException ex)
        {
            throw new ConfigurationException($"{EnvironmentVariables.ClientId}: {ex.Message}", [EnvironmentVariables.ClientId]);
        }

        if (usesServiceConnection)
        {
            // fails here when the pipeline's own variables are missing, before the command starts
            _ = ServiceConnection.FromVariables(_variables);
        }

        return ConnectionTarget.ForEnvironmentVariables(
            environment, clientId, tenantId, usesServiceConnection ? AuthMode.ServiceConnection : AuthMode.ClientSecret);
    }
}
