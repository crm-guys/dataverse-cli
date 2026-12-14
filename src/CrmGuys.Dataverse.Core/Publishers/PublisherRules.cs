using System.Text;
using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.Publishers;

/// <summary>The rules Dataverse sets for publisher values, checked before anything is sent.</summary>
public static partial class PublisherRules
{
    /// <summary>The smallest option value prefix.</summary>
    public const int MinOptionValuePrefix = 10000;

    /// <summary>The largest option value prefix.</summary>
    public const int MaxOptionValuePrefix = 99999;

    /// <summary>Checks a customization prefix: 2 to 8 lower-case letters and digits, starting with a letter, not starting with <c>mscrm</c>.</summary>
    /// <param name="prefix">The prefix.</param>
    /// <exception cref="InputException">The prefix breaks the rules.</exception>
    public static void ValidatePrefix(string? prefix)
    {
        if (prefix is null || !PrefixPattern().IsMatch(prefix) || prefix.StartsWith("mscrm", StringComparison.Ordinal))
        {
            throw new InputException(
                $"'{prefix}' is not a valid customization prefix: use 2 to 8 lower-case letters and digits, starting with a letter and not with 'mscrm'.");
        }
    }

    /// <summary>Checks an option value prefix.</summary>
    /// <param name="value">The option value prefix.</param>
    /// <exception cref="InputException">The value is outside <see cref="MinOptionValuePrefix"/> to <see cref="MaxOptionValuePrefix"/>.</exception>
    public static void ValidateOptionValuePrefix(int value)
    {
        if (value is < MinOptionValuePrefix or > MaxOptionValuePrefix)
        {
            throw new InputException($"The option value prefix must be from {MinOptionValuePrefix} to {MaxOptionValuePrefix}, not {value}.");
        }
    }

    /// <summary>
    /// Derives an option value prefix from a customization prefix. The same customization prefix
    /// always gives the same value, so creating a publisher is repeatable.
    /// </summary>
    /// <param name="prefix">A valid customization prefix.</param>
    /// <returns>A value from <see cref="MinOptionValuePrefix"/> to <see cref="MaxOptionValuePrefix"/>.</returns>
    public static int DefaultOptionValuePrefix(string prefix)
    {
        ValidatePrefix(prefix);

        // 32-bit FNV-1a: stable across processes and platforms, unlike string.GetHashCode
        var hash = 2166136261u;
        foreach (var b in Encoding.ASCII.GetBytes(prefix))
        {
            hash = unchecked((hash ^ b) * 16777619u);
        }

        return MinOptionValuePrefix + (int)(hash % (MaxOptionValuePrefix - MinOptionValuePrefix + 1));
    }

    [GeneratedRegex("^[a-z][a-z0-9]{1,7}$", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixPattern();
}
