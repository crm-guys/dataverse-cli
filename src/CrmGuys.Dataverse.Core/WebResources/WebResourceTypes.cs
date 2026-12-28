using System.Globalization;
using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>Tells the type and language of a web resource from its file name.</summary>
internal static partial class WebResourceTypes
{
    /// <summary>The type of a script.</summary>
    internal const int Script = 3;

    /// <summary>The type of a language file (RESX).</summary>
    internal const int LanguageFile = 12;

    private static readonly Dictionary<string, int> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".htm"] = 1,
        [".html"] = 1,
        [".css"] = 2,
        [".js"] = Script,
        // Dataverse has no type for JSON; Microsoft's own JSON web resources are scripts
        [".json"] = Script,
        [".xml"] = 4,
        [".png"] = 5,
        [".jpg"] = 6,
        [".jpeg"] = 6,
        [".gif"] = 7,
        [".xap"] = 8,
        [".xsl"] = 9,
        [".xslt"] = 9,
        [".ico"] = 10,
        [".svg"] = 11,
        [".resx"] = LanguageFile,
    };

    /// <summary>Gets the file extensions of web resources, for messages.</summary>
    internal static string Extensions { get; } = string.Join(", ", ByExtension.Keys);

    /// <summary>Finds the web resource type of a file.</summary>
    /// <param name="path">The path or name of the file.</param>
    /// <returns>The <c>webresourcetype</c>, or <see langword="null"/> when the extension belongs to no type.</returns>
    internal static int? Find(string path) => ByExtension.TryGetValue(Path.GetExtension(path), out var type) ? type : null;

    /// <summary>Splits the name of a language file such as <c>account.1031.resx</c>.</summary>
    /// <param name="name">The name or path.</param>
    /// <returns>The part before the language and the language code, or <see langword="null"/> when the name holds no language.</returns>
    internal static (string BaseName, int Language)? SplitLanguage(string name)
    {
        var match = LanguageSuffix().Match(name);
        return match.Success
            ? (name[..match.Index], int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            : null;
    }

    [GeneratedRegex(@"\.([1-9]\d{3,4})\.resx$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LanguageSuffix();
}
