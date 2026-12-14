using System.Globalization;
using System.Text;

namespace CrmGuys.Dataverse.Core.Labels;

/// <summary>
/// The text of a label as the caller gives it: the text in the default language, and translations
/// keyed by language code. Written as one value, the parts are separated by <c>|</c>: the first
/// part is the default language, every later part is <c>&lt;lcid&gt;=&lt;text&gt;</c>, for example
/// <c>Project|1031=Projekt</c>. A backslash escapes <c>|</c> and itself.
/// </summary>
public sealed class LabelText
{
    private LabelText(string text, IReadOnlyDictionary<int, string> translations)
    {
        Text = text;
        Translations = translations;
    }

    /// <summary>Gets the text in the default language.</summary>
    public string Text { get; }

    /// <summary>Gets the translations, keyed by language code.</summary>
    public IReadOnlyDictionary<int, string> Translations { get; }

    /// <summary>Creates a label text in the default language only.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The label text.</returns>
    /// <exception cref="InputException"><paramref name="text"/> is blank.</exception>
    public static LabelText Of(string text) => Of(text, new Dictionary<int, string>());

    /// <summary>Creates a label text with translations.</summary>
    /// <param name="text">The text in the default language.</param>
    /// <param name="translations">The translations, keyed by language code.</param>
    /// <returns>The label text.</returns>
    /// <exception cref="InputException">A text is blank or a key is not a language code.</exception>
    public static LabelText Of(string text, IReadOnlyDictionary<int, string> translations)
    {
        ArgumentNullException.ThrowIfNull(translations);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InputException("A label needs a text in the default language.");
        }

        foreach (var (lcid, translation) in translations)
        {
            LanguageCode.Validate(lcid);
            if (string.IsNullOrWhiteSpace(translation))
            {
                throw new InputException(string.Create(CultureInfo.InvariantCulture, $"The {lcid} text of label '{text}' is blank."));
            }
        }

        return new LabelText(text, new Dictionary<int, string>(translations));
    }

    /// <summary>Parses a label written as <c>text|lcid=text|...</c>.</summary>
    /// <param name="value">The label, such as <c>Project|1031=Projekt</c>.</param>
    /// <returns>The label text.</returns>
    /// <exception cref="InputException">The value is blank, a part after the first is not <c>lcid=text</c>, or a language appears twice.</exception>
    public static LabelText Parse(string? value)
    {
        var parts = Split(value ?? string.Empty);
        var translations = new Dictionary<int, string>();
        foreach (var part in parts.Skip(1))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                throw new InputException($"'{part}' in label '{value}' needs a language code: write <lcid>=<text>, such as 1031=Projekt.");
            }

            var lcid = LanguageCode.Parse(part[..equals]);
            if (!translations.TryAdd(lcid, part[(equals + 1)..]))
            {
                throw new InputException(string.Create(CultureInfo.InvariantCulture, $"Label '{value}' has more than one {lcid} text."));
            }
        }

        return Of(parts[0], translations);
    }

    /// <summary>Returns the label in the form <see cref="Parse"/> reads.</summary>
    /// <returns>The label, such as <c>Project|1031=Projekt</c>.</returns>
    public override string ToString() =>
        string.Join('|', Translations.OrderBy(t => t.Key).Select(t => $"{t.Key.ToString(CultureInfo.InvariantCulture)}={Escape(t.Value)}").Prepend(Escape(Text)));

    private static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);

    private static List<string> Split(string value)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length && value[i + 1] is '|' or '\\')
            {
                current.Append(value[++i]);
            }
            else if (c == '|')
            {
                parts.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        parts.Add(current.ToString());
        return parts;
    }
}
