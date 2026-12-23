using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// What a run connects to and how it signs in: a profile, or the environment variables of a run
/// without a profile.
/// </summary>
public sealed record ConnectionTarget
{
    private ConnectionTarget(EnvironmentUrl environment, ResolvedProfile? profile, ProfileAuth? auth)
    {
        Environment = environment;
        Profile = profile;
        Auth = auth;
    }

    /// <summary>Gets the environment.</summary>
    public EnvironmentUrl Environment { get; }

    /// <summary>Gets the profile, or <see langword="null"/> when environment variables configure the run.</summary>
    public ResolvedProfile? Profile { get; }

    /// <summary>Gets how the run signs in, or <see langword="null"/> when the profile has not signed in yet.</summary>
    public ProfileAuth? Auth { get; }

    /// <summary>Gets the profile name, or <see langword="null"/> when environment variables configure the run.</summary>
    public string? ProfileName => Profile?.Profile.Name;

    /// <summary>Gets the scope under which server affinity is kept: the profile name, or a scope of its own for runs without a profile.</summary>
    public string AffinityScope => ProfileName ?? AffinityStore.EnvironmentScope;

    /// <summary>Creates the target of a profile.</summary>
    /// <param name="profile">The resolved profile.</param>
    /// <returns>The target.</returns>
    public static ConnectionTarget ForProfile(ResolvedProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new ConnectionTarget(profile.Profile.Environment, profile, profile.Profile.Auth);
    }

    /// <summary>Creates the target of a run configured by environment variables.</summary>
    /// <param name="environment">The environment.</param>
    /// <param name="clientId">The client ID of the app registration.</param>
    /// <param name="tenantId">The tenant.</param>
    /// <param name="mode">How the app signs in: with a client secret or a service connection.</param>
    /// <returns>The target.</returns>
    public static ConnectionTarget ForEnvironmentVariables(EnvironmentUrl environment, Guid clientId, Guid tenantId, AuthMode mode = AuthMode.ClientSecret)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return new ConnectionTarget(environment, null, new ProfileAuth(mode, clientId, tenantId));
    }
}
