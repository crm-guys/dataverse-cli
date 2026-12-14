using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core;

/// <summary>Validates unique names of publishers and solutions: a letter, then letters, digits and underscores.</summary>
internal static partial class UniqueNames
{
    /// <summary>Checks a unique name and throws when it breaks the rules.</summary>
    /// <param name="value">The unique name.</param>
    /// <param name="what">What the name is for, used in the message, such as <c>solution</c>.</param>
    /// <param name="maxLength">The longest name Dataverse accepts.</param>
    /// <exception cref="InputException">The name breaks the rules.</exception>
    internal static void Validate(string? value, string what, int maxLength)
    {
        if (value is null || value.Length > maxLength || !Pattern().IsMatch(value))
        {
            throw new InputException(
                $"'{value}' is not a valid {what} unique name: use up to {maxLength} letters, digits and '_', starting with a letter.");
        }
    }

    /// <summary>Checks a display name: not blank and not too long.</summary>
    /// <param name="value">The display name.</param>
    /// <param name="what">What the name is for, used in the message, such as <c>solution</c>.</param>
    /// <param name="maxLength">The longest name Dataverse accepts.</param>
    /// <exception cref="InputException">The name is blank or too long.</exception>
    internal static void ValidateDisplayName(string? value, string what, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
        {
            throw new InputException($"The {what} display name must be 1 to {maxLength} characters.");
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
