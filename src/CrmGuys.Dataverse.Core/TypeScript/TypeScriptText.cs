using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Writes the parts of TypeScript declarations as lines.</summary>
internal static partial class TypeScriptText
{
    private const string EmptyName = "_EmptyString";

    private static readonly HashSet<string> Keywords = ["import", "export", "class", "enum", "var", "for", "if", "else", "const", "true", "false"];

    /// <summary>Makes an identifier of a text: leaves out what an identifier must not hold.</summary>
    /// <param name="text">The text, such as the name of a form.</param>
    /// <returns>The identifier.</returns>
    internal static string Identifier(string? text)
    {
        var name = NoWord().Replace(text ?? string.Empty, string.Empty);
        return name.Length == 0 ? EmptyName : char.IsAsciiDigit(name[0]) || Keywords.Contains(name) ? "_" + name : name;
    }

    /// <summary>Writes a string literal.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The literal with its quotes.</returns>
    internal static string Literal(string text) =>
        $"\"{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"";

    /// <summary>Adds <c>null</c> to a type.</summary>
    /// <param name="type">The type.</param>
    /// <param name="canBeNull">Whether to add it.</param>
    /// <returns>The type.</returns>
    internal static string OrNull(string type, bool canBeNull = true) => canBeNull ? $"{type} | null" : type;

    /// <summary>Writes an interface.</summary>
    /// <param name="name">The name.</param>
    /// <param name="extends">What it extends, separated by commas, or <see langword="null"/>.</param>
    /// <param name="members">The members without semicolons.</param>
    /// <returns>The lines.</returns>
    internal static IEnumerable<string> Interface(string name, string? extends, IEnumerable<string> members) =>
        [$"interface {name} {(extends is null ? string.Empty : $"extends {extends} ")}{{", .. members.Select(m => $"  {m};"), "}"];

    /// <summary>Writes a block such as a namespace.</summary>
    /// <param name="head">What comes before the opening brace.</param>
    /// <param name="body">The lines in it.</param>
    /// <returns>The lines.</returns>
    internal static IEnumerable<string> Block(string head, IEnumerable<string> body) => [$"{head} {{", .. body.Select(line => $"  {line}"), "}"];

    [GeneratedRegex(@"[^\w]")]
    private static partial Regex NoWord();
}
