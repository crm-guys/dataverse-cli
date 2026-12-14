using System.Globalization;

namespace CrmGuys.Dataverse.Core.Labels;

/// <summary>Checks and parses language codes (LCIDs), such as 1033 for English (United States).</summary>
public static class LanguageCode
{
    private const int Min = 1025;
    private const int Max = 65535;

    /// <summary>Checks that a number can be a language code.</summary>
    /// <param name="lcid">The language code.</param>
    /// <exception cref="InputException">The number is not a language code.</exception>
    public static void Validate(int lcid)
    {
        if (lcid is < Min or > Max)
        {
            throw new InputException(string.Create(CultureInfo.InvariantCulture, $"{lcid} is not a language code: use an LCID such as 1033 or 1031."));
        }
    }

    /// <summary>Parses a language code.</summary>
    /// <param name="value">The language code as text, such as <c>1031</c>.</param>
    /// <returns>The language code.</returns>
    /// <exception cref="InputException"><paramref name="value"/> is not a language code.</exception>
    public static int Parse(string? value)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var lcid))
        {
            throw new InputException($"'{value}' is not a language code: use an LCID such as 1033 or 1031.");
        }

        Validate(lcid);
        return lcid;
    }
}
