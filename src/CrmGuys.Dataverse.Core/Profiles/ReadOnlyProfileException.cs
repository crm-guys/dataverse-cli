namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>A change was refused because the profile in use is read-only. Nothing was changed.</summary>
public sealed class ReadOnlyProfileException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public ReadOnlyProfileException()
        : base("The profile is read-only.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes what was refused.</param>
    public ReadOnlyProfileException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes what was refused.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public ReadOnlyProfileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for a profile and its environment.</summary>
    /// <param name="profileName">The name of the read-only profile.</param>
    /// <param name="environment">The environment that was to be changed.</param>
    public ReadOnlyProfileException(string profileName, EnvironmentUrl environment)
        : base($"Profile '{profileName}' is read-only, so dv changes nothing in {environment}.")
    {
        ProfileName = profileName;
        Environment = environment;
    }

    /// <summary>Gets the name of the read-only profile, if known.</summary>
    public string? ProfileName { get; }

    /// <summary>Gets the environment that was to be changed, if known.</summary>
    public EnvironmentUrl? Environment { get; }
}
