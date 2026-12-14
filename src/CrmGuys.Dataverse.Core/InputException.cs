namespace CrmGuys.Dataverse.Core;

/// <summary>
/// A value supplied by the caller is invalid, for example a profile name with forbidden
/// characters or a malformed solution version. Retrying with the same input fails again.
/// </summary>
public sealed class InputException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public InputException()
        : base("The input is invalid.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes which value is invalid and why.</param>
    public InputException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes which value is invalid and why.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public InputException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
