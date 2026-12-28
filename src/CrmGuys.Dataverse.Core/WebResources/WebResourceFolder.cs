using System.Text.RegularExpressions;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>
/// Reads the web resources of a folder. The name of each is its path below the folder, and
/// <c>account.1031.resx</c> next to <c>account.js</c> is a language file of that script.
/// </summary>
public static partial class WebResourceFolder
{
    private const int NamesInMessage = 5;

    /// <summary>Reads a folder with all its subfolders. Files and folders whose name starts with a dot are left out.</summary>
    /// <param name="folder">The absolute path of the folder.</param>
    /// <param name="namePrefix">What every name starts with, such as <c>cts_/</c>, or <see langword="null"/>.</param>
    /// <returns>The files, ordered by name.</returns>
    /// <exception cref="InputException">The folder cannot be read or holds no web resources, or a name has no publisher prefix.</exception>
    public static WebResourceSource Read(string folder, string? namePrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        List<string> paths;
        try
        {
            paths = [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(folder, p).Replace('\\', '/'))
                .Where(p => !p.Split('/').Any(part => part.StartsWith('.')))
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot read '{folder}': {ex.Message}", ex);
        }

        var included = paths.Where(IsWebResource).ToList();
        if (included.Count == 0)
        {
            throw new InputException($"'{folder}' holds no web resources. They have one of these extensions: {WebResourceTypes.Extensions}.");
        }

        var names = included.ToDictionary(path => path, path => namePrefix + path);
        var unnamed = names.Values.Where(name => !PublisherPrefix().IsMatch(name)).ToList();
        if (unnamed.Count > 0)
        {
            var more = unnamed.Count > NamesInMessage ? $" and {unnamed.Count - NamesInMessage} more" : string.Empty;
            throw new InputException(
                $"The names of web resources start with a publisher prefix such as 'cts_', but these do not: {string.Join(", ", unnamed.Take(NamesInMessage))}{more}. "
                + "Pass the folder that holds the folder 'cts_', or set the start of the names with --name-prefix.");
        }

        // possible on file systems that tell upper and lower case apart; Dataverse does not
        if (names.Values.GroupBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } same)
        {
            throw new InputException($"These files differ only in upper and lower case, which Dataverse does not tell apart: {string.Join(", ", same)}.");
        }

        var languageFiles = names.Values
            .Where(name => WebResourceTypes.SplitLanguage(name) is not null)
            .ToLookup(name => WebResourceTypes.SplitLanguage(name)!.Value.BaseName + ".js", StringComparer.OrdinalIgnoreCase);
        var files = names.Select(entry => new WebResourceFile
        {
            Name = entry.Value,
            Path = Path.GetFullPath(entry.Key, folder),
            Type = WebResourceTypes.Find(entry.Key)!.Value,
            Language = WebResourceTypes.SplitLanguage(entry.Value)?.Language,
            LanguageFiles = [.. languageFiles[entry.Value]],
        });
        return new WebResourceSource(folder, null, [.. files], [.. paths.Except(included)]);
    }

    // build tools leave JSON files of their own in the output, so JSON has to be listed in dv_sync.json
    private static bool IsWebResource(string path) =>
        WebResourceTypes.Find(path) is not null && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]{1,7}_", RegexOptions.CultureInvariant)]
    private static partial Regex PublisherPrefix();
}
