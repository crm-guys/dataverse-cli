using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>
/// Reads and writes <c>dv_sync.json</c>, which lists the files a project deploys as web
/// resources. Comments and trailing commas are allowed, and properties outside of
/// <c>solution</c> and <c>webresources</c> are left to others.
/// </summary>
public static class WebResourceConfig
{
    /// <summary>The usual name of the file.</summary>
    public const string FileName = "dv_sync.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Reads a file.</summary>
    /// <param name="path">The absolute path of the file; the paths in it are relative to its folder.</param>
    /// <returns>The files, each language file once, also when several scripts use it.</returns>
    /// <exception cref="InputException">The file cannot be read, or an entry is wrong. The message lists every wrong entry.</exception>
    public static WebResourceSource Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InputException($"Cannot read '{path}': {ex.Message}", ex);
        }

        var reader = new Reader(Path.GetDirectoryName(path)!);
        reader.CheckProperties("webresources", document?.WebResources?.Unknown, "files");
        var entries = document?.WebResources?.Files ?? [];
        for (var i = 0; i < entries.Count; i++)
        {
            reader.Add(entries[i], $"webresources.files[{i}]");
        }

        if (reader.Errors.Count > 0)
        {
            throw new InputException($"'{path}' has errors:\n  {string.Join("\n  ", reader.Errors)}");
        }

        return reader.Files.Count > 0
            ? new WebResourceSource(path, string.IsNullOrWhiteSpace(document!.Solution) ? null : document.Solution, [.. reader.Files.Values], [])
            : throw new InputException($"'{path}' lists no files under webresources.files.");
    }

    /// <summary>Creates <c>dv_sync.json</c> in a folder.</summary>
    /// <param name="directory">The absolute path of the folder.</param>
    /// <param name="solution">The unique name of the solution, or <see langword="null"/> to leave it out.</param>
    /// <param name="source">The files to list, or <see langword="null"/> for one entry that shows the format.</param>
    /// <param name="overwrite">Whether an existing file is replaced.</param>
    /// <returns>The absolute path of the file.</returns>
    /// <exception cref="InputException">The file exists already, or cannot be written.</exception>
    public static string Create(string directory, string? solution, WebResourceSource? source, bool overwrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var path = Path.Combine(directory, FileName);
        if (!overwrite && File.Exists(path))
        {
            throw new InputException($"'{path}' exists already. Pass --force to replace it.");
        }

        var document = new Document { Solution = solution, WebResources = new Section { Files = source is null ? [Example()] : [.. Entries(source, directory)] } };
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(document, JsonOptions) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot write '{path}': {ex.Message}", ex);
        }

        return path;
    }

    private static IEnumerable<FileEntry> Entries(WebResourceSource source, string directory)
    {
        var byName = source.Files.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var nested = source.Files.SelectMany(f => f.LanguageFiles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return source.Files.Where(f => !nested.Contains(f.Name)).Select(f => new FileEntry
        {
            UniqueName = f.Name,
            File = Relative(f),
            LanguageFiles = f.LanguageFiles.Count == 0
                ? null
                : [.. f.LanguageFiles.Select(name => new LanguageEntry { UniqueName = name, File = Relative(byName[name]) })],
        });

        string Relative(WebResourceFile file) => Path.GetRelativePath(directory, file.Path).Replace('\\', '/');
    }

    private static FileEntry Example() => new()
    {
        UniqueName = "cts_/scripts/account.js",
        DisplayName = "Account form",
        File = "dist/cts_/scripts/account.js",
        LanguageFiles =
        [
            new LanguageEntry { UniqueName = "cts_/strings/account.1031.resx", File = "dist/cts_/strings/account.1031.resx" },
            new LanguageEntry { UniqueName = "cts_/strings/account.1033.resx", File = "dist/cts_/strings/account.1033.resx" },
        ],
    };

    private sealed class Reader(string directory)
    {
        internal List<string> Errors { get; } = [];

        internal Dictionary<string, WebResourceFile> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

        internal void CheckProperties(string where, Dictionary<string, JsonElement>? unknown, string known)
        {
            foreach (var name in unknown?.Keys ?? Enumerable.Empty<string>())
            {
                Errors.Add($"{where}: unknown property '{name}'; use {known}.");
            }
        }

        internal void Add(FileEntry? entry, string where)
        {
            CheckProperties(where, entry?.Unknown, "uniquename, displayname, file and languagefiles");
            if (Create(entry, where) is not { } file)
            {
                return;
            }

            var languageFiles = new List<string>();
            var entries = entry!.LanguageFiles ?? [];
            if (entries.Count > 0 && file.Type != WebResourceTypes.Script)
            {
                Errors.Add($"{where}: only a script has languagefiles, not '{file.Name}'.");
            }

            for (var i = 0; i < entries.Count; i++)
            {
                if (CreateLanguageFile(entries[i], $"{where}.languagefiles[{i}]") is { } languageFile)
                {
                    languageFiles.Add(languageFile.Name);
                }
            }

            Register(file with { LanguageFiles = [.. languageFiles.Distinct(StringComparer.OrdinalIgnoreCase)] }, where);
        }

        // several scripts can share a language file, so that one may be listed again with the same values
        private bool Register(WebResourceFile file, string where)
        {
            if (Files.TryAdd(file.Name, file))
            {
                return true;
            }

            var other = Files[file.Name];
            if (file.Type == WebResourceTypes.LanguageFile && other == file with { LanguageFiles = other.LanguageFiles })
            {
                return true;
            }

            Errors.Add($"{where}: '{file.Name}' is listed before{(file.Type == WebResourceTypes.LanguageFile ? " with other values" : string.Empty)}.");
            return false;
        }

        private WebResourceFile? CreateLanguageFile(LanguageEntry? entry, string where)
        {
            CheckProperties(where, entry?.Unknown, "uniquename, displayname, file and language");
            if (Create(entry, where) is not { } file)
            {
                return null;
            }

            if (file.Type != WebResourceTypes.LanguageFile)
            {
                Errors.Add($"{where}: '{entry!.File}' is no .resx file.");
                return null;
            }

            file = file with { Language = entry!.Language ?? file.Language };
            if (file.Language is null)
            {
                Errors.Add($"{where}: the language of '{file.Name}' is unknown; name it like 'account.1031.resx', or set language.");
                return null;
            }

            return Register(file, where) ? file : null;
        }

        private WebResourceFile? Create(Entry? entry, string where)
        {
            if (string.IsNullOrWhiteSpace(entry?.UniqueName) || string.IsNullOrWhiteSpace(entry.File))
            {
                Errors.Add($"{where}: uniquename and file are required.");
                return null;
            }

            var path = Path.GetFullPath(entry.File.Replace('\\', '/'), directory);
            if (!File.Exists(path))
            {
                Errors.Add($"{where}: the file '{entry.File}' does not exist.");
                return null;
            }

            if (WebResourceTypes.Find(path) is not { } type)
            {
                Errors.Add($"{where}: '{entry.File}' is no web resource; the extensions are {WebResourceTypes.Extensions}.");
                return null;
            }

            return new WebResourceFile
            {
                Name = entry.UniqueName,
                Path = path,
                DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName) ? null : entry.DisplayName,
                Type = type,
                Language = type == WebResourceTypes.LanguageFile
                    ? (WebResourceTypes.SplitLanguage(entry.UniqueName) ?? WebResourceTypes.SplitLanguage(path))?.Language
                    : null,
            };
        }
    }

    private sealed class Document
    {
        [JsonPropertyName("solution")]
        public string? Solution { get; set; }

        [JsonPropertyName("webresources")]
        public Section? WebResources { get; set; }
    }

    private sealed class Section
    {
        [JsonPropertyName("files")]
        public List<FileEntry?>? Files { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }

    private abstract class Entry
    {
        [JsonPropertyName("uniquename")]
        [JsonPropertyOrder(-3)]
        public string? UniqueName { get; set; }

        [JsonPropertyName("displayname")]
        [JsonPropertyOrder(-2)]
        public string? DisplayName { get; set; }

        [JsonPropertyName("file")]
        [JsonPropertyOrder(-1)]
        public string? File { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; set; }
    }

    private sealed class FileEntry : Entry
    {
        [JsonPropertyName("languagefiles")]
        public List<LanguageEntry?>? LanguageFiles { get; set; }
    }

    private sealed class LanguageEntry : Entry
    {
        [JsonPropertyName("language")]
        public int? Language { get; set; }
    }
}
