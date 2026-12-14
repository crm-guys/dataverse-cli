namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// A profile operation failed: the profile does not exist or already exists, nothing selects a
/// profile, or the profile store cannot be read.
/// </summary>
public sealed class ProfileException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public ProfileException()
        : base("The profile operation failed.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes what failed.</param>
    public ProfileException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes what failed.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public ProfileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
