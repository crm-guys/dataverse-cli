using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// The rules for profile names: 1 to 64 letters, digits, hyphens and underscores, starting with a
/// letter or digit. Names are compared without regard to case.
/// </summary>
public static partial class ProfileName
{
    /// <summary>Gets the comparer that decides whether two profile names are the same.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>Checks a profile name against the rules.</summary>
    /// <param name="name">The name to check.</param>
    /// <returns><see langword="true"/> when <paramref name="name"/> is a valid profile name.</returns>
    public static bool IsValid(string? name) => name is not null && Pattern().IsMatch(name);

    /// <summary>Checks a profile name against the rules and throws when it breaks them.</summary>
    /// <param name="name">The name to check.</param>
    /// <exception cref="InputException"><paramref name="name"/> is not a valid profile name.</exception>
    public static void Validate(string? name)
    {
        if (!IsValid(name))
        {
            throw new InputException(
                $"'{name}' is not a valid profile name: use 1 to 64 letters, digits, '-' and '_', starting with a letter or digit.");
        }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
