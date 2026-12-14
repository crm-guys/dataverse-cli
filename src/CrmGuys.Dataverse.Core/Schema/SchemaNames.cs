using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>
/// The rules for schema names of new tables, columns and choices: lower case, starting with the
/// customization prefix of the solution's publisher and an underscore, followed by lower-case
/// letters, digits and underscores.
/// </summary>
public static partial class SchemaNames
{
    /// <summary>Checks a schema name and throws when it breaks the rules.</summary>
    /// <param name="schemaName">The schema name, such as <c>cts_project</c>.</param>
    /// <param name="prefix">The customization prefix of the publisher, such as <c>cts</c>.</param>
    /// <param name="what">What the name is for, used in the message, such as <c>table</c>.</param>
    /// <exception cref="InputException">The name breaks the rules.</exception>
    public static void Validate(string? schemaName, string prefix, string what)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        if (string.IsNullOrEmpty(schemaName))
        {
            throw new InputException($"The {what} needs a schema name, such as {prefix}_name.");
        }

        if (!string.Equals(schemaName, schemaName.ToLowerInvariant(), StringComparison.Ordinal))
        {
            throw new InputException($"The {what} schema name '{schemaName}' must be lower case: use '{schemaName.ToLowerInvariant()}'.");
        }

        if (!schemaName.StartsWith(prefix + "_", StringComparison.Ordinal))
        {
            throw new InputException($"The {what} schema name '{schemaName}' must start with '{prefix}_', the prefix of the solution's publisher.");
        }

        if (!Pattern().IsMatch(schemaName[(prefix.Length + 1)..]))
        {
            throw new InputException(
                $"The {what} schema name '{schemaName}' may contain only lower-case letters, digits and '_' after '{prefix}_', starting with a letter or digit.");
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
