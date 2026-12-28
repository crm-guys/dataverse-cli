using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>What TypeScript declarations are generated for, and where they go.</summary>
public sealed partial record TypeScriptSettings
{
    /// <summary>The folder the declarations go to when none is given, relative to the project.</summary>
    public const string DefaultOutput = "typings/XRM";

    /// <summary>The namespace of the table interfaces when none is given, as in the examples of XrmDefinitelyTyped.</summary>
    public const string DefaultNamespace = "XDT";

    /// <summary>Gets the absolute path of the project's folder, which results name files relative to.</summary>
    public required string Directory { get; init; }

    /// <summary>Gets the absolute path of the folder for the declarations.</summary>
    public required string Output { get; init; }

    /// <summary>
    /// Gets the language code of form names and choice labels, or <see langword="null"/> for the
    /// base language of the environment.
    /// </summary>
    public int? Language { get; init; }

    /// <summary>Gets the unique names of the solutions whose tables are generated.</summary>
    public IReadOnlyList<string> Solutions { get; init; } = [];

    /// <summary>Gets the logical names of further tables.</summary>
    public IReadOnlyList<string> Tables { get; init; } = [];

    /// <summary>Gets the namespace of the table interfaces, or an empty string for none.</summary>
    public string Namespace { get; init; } = DefaultNamespace;

    /// <summary>
    /// Gets the absolute path of the folder that XrmQuery goes to as JavaScript, to deploy it as a web
    /// resource, or <see langword="null"/> to leave it out.
    /// </summary>
    public string? JsLib { get; init; }

    /// <summary>
    /// Gets the absolute path of the folder that the base class for form scripts goes to as
    /// TypeScript, or <see langword="null"/> to leave it out.
    /// </summary>
    public string? TsLib { get; init; }

    /// <summary>Reads the section <c>typescript</c> of a <c>dv_sync.json</c>.</summary>
    /// <param name="path">The file, the folder that holds it, or <see langword="null"/> for the working directory.</param>
    /// <param name="workingDirectory">The absolute path that <paramref name="path"/> is relative to.</param>
    /// <returns>
    /// The settings. Without a file in the working directory they name no tables, and the output is
    /// relative to the working directory.
    /// </returns>
    /// <exception cref="InputException">The file does not exist, cannot be read, or holds an unknown property.</exception>
    public static TypeScriptSettings Read(string? path, string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        if (DvSyncFile.Find(path, workingDirectory) is not { } file)
        {
            return path is null
                ? new TypeScriptSettings { Directory = workingDirectory, Output = Path.GetFullPath(DefaultOutput, workingDirectory) }
                : throw new InputException($"'{Path.GetFullPath(path, workingDirectory)}' does not exist or holds no {DvSyncFile.Name}.");
        }

        var section = DvSyncFile.Read<Document>(file)?.TypeScript;
        if (section?.Unknown?.Keys.FirstOrDefault() is { } unknown)
        {
            throw new InputException(
                $"'{file}' has an unknown property 'typescript.{unknown}'; use output, language, solutions, tables, namespace, jslib and tslib.");
        }

        var directory = Path.GetDirectoryName(file)!;
        return new TypeScriptSettings
        {
            Directory = directory,
            Output = Folder(section?.Output) ?? Path.GetFullPath(DefaultOutput, directory),
            Language = section?.Language,
            Solutions = section?.Solutions ?? [],
            Tables = section?.Tables ?? [],
            Namespace = section?.Namespace ?? DefaultNamespace,
            JsLib = Folder(section?.JsLib),
            TsLib = Folder(section?.TsLib),
        };

        string? Folder(string? relative) => string.IsNullOrWhiteSpace(relative) ? null : Path.GetFullPath(relative.Replace('\\', '/'), directory);
    }

    /// <summary>Adds the section <c>typescript</c> to the <c>dv_sync.json</c> of a folder, or creates the file with it.</summary>
    /// <param name="directory">The absolute path of the folder.</param>
    /// <param name="solution">The unique name of the solution whose tables are generated, or <see langword="null"/>.</param>
    /// <param name="language">The language code, or <see langword="null"/> to leave it out.</param>
    /// <returns>The absolute path of the file.</returns>
    /// <exception cref="InputException">The file has the section already, holds comments that would get lost, or cannot be read or written.</exception>
    public static string AddTo(string directory, string? solution, int? language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = Path.Combine(directory, DvSyncFile.Name);
        var section = JsonSerializer.SerializeToElement(
            new Section
            {
                Output = DefaultOutput,
                Language = language,
                Solutions = solution is null ? null : [solution],
                Tables = solution is null ? ["account", "contact"] : [],
            },
            DvSyncFile.JsonOptions);
        var content = File.Exists(path) ? DvSyncFile.Read<Dictionary<string, JsonElement>>(path) ?? [] : [];
        if (content.ContainsKey("typescript"))
        {
            throw new InputException($"'{path}' has the section 'typescript' already.");
        }

        if (File.Exists(path) && HasComments(File.ReadAllText(path)))
        {
            throw new InputException(
                $"'{path}' holds comments, which would get lost. Add this yourself:\n\"typescript\": {JsonSerializer.Serialize(section, DvSyncFile.JsonOptions)}");
        }

        content["typescript"] = section;
        DvSyncFile.Write(path, content);
        return path;
    }

    /// <summary>Checks the values.</summary>
    /// <exception cref="InputException">No table is named, or the namespace is no identifier.</exception>
    internal void Validate()
    {
        if (Solutions.Count + Tables.Count == 0)
        {
            throw new InputException(
                $"Name the tables to generate types for, with 'solutions' or 'tables' in the section 'typescript' of {DvSyncFile.Name}, or with --solution or --table.");
        }

        if (Namespace.Length > 0 && !NamespacePattern().IsMatch(Namespace))
        {
            throw new InputException($"'{Namespace}' is not a valid namespace: use letters, digits and '_', starting with a letter.");
        }
    }

    private static bool HasComments(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamespacePattern();

    private sealed class Document
    {
        [JsonPropertyName("typescript")]
        public Section? TypeScript { get; set; }
    }

    private sealed class Section
    {
        [JsonPropertyName("output")]
        public string? Output { get; set; }

        [JsonPropertyName("language")]
        public int? Language { get; set; }

        [JsonPropertyName("solutions")]
        public List<string>? Solutions { get; set; }

        [JsonPropertyName("tables")]
        public List<string>? Tables { get; set; }

        [JsonPropertyName("namespace")]
        public string? Namespace { get; set; }

        [JsonPropertyName("jslib")]
        public string? JsLib { get; set; }

        [JsonPropertyName("tslib")]
        public string? TsLib { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }
}
