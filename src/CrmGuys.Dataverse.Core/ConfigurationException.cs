namespace CrmGuys.Dataverse.Core;

/// <summary>
/// Environment variables that configure a run are missing or invalid. Retrying with the same
/// environment fails again; nothing was changed.
/// </summary>
public sealed class ConfigurationException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public ConfigurationException()
        : this("The configuration is invalid.", [])
    {
    }

    /// <summary>Creates the exception without naming variables.</summary>
    /// <param name="message">Describes what is wrong.</param>
    public ConfigurationException(string message)
        : this(message, [])
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes what is wrong.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public ConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Variables = [];
    }

    /// <summary>Creates the exception for the variables that are missing or invalid.</summary>
    /// <param name="message">Describes what is wrong.</param>
    /// <param name="variables">The names of the variables to fix.</param>
    public ConfigurationException(string message, IReadOnlyList<string> variables)
        : base(message)
    {
        ArgumentNullException.ThrowIfNull(variables);
        Variables = variables;
    }

    /// <summary>Gets the names of the environment variables to fix.</summary>
    public IReadOnlyList<string> Variables { get; }
}
