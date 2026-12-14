namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>
/// A component to create exists already, but as something other than what was asked for, such as
/// a text column where a lookup column was requested. Nothing was changed.
/// </summary>
public sealed class SchemaConflictException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public SchemaConflictException()
        : base("A component with that name exists already as something else.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes the existing component and what was asked for.</param>
    public SchemaConflictException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes the existing component and what was asked for.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public SchemaConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
