namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>A local file and the web resource it is deployed as.</summary>
public sealed record WebResourceFile
{
    /// <summary>Gets the unique name of the web resource, such as <c>cts_/scripts/main.js</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the absolute path of the file.</summary>
    public required string Path { get; init; }

    /// <summary>
    /// Gets the display name, or <see langword="null"/> to keep the one an existing web resource
    /// has and to give a new one its unique name.
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the language code of a language file, if known.</summary>
    public int? Language { get; init; }

    /// <summary>Gets the names of the language files a script takes its strings from.</summary>
    public IReadOnlyList<string> LanguageFiles { get; init; } = [];

    /// <summary>Gets the web resource type (<c>webresourcetype</c>), such as 3 for a script.</summary>
    public required int Type { get; init; }
}

/// <summary>The files of one deployment.</summary>
/// <param name="Path">The absolute path of the folder or of <c>dv_sync.json</c>.</param>
/// <param name="Solution">The unique name of the solution <c>dv_sync.json</c> names, if any.</param>
/// <param name="Files">The files; no two have the same name.</param>
/// <param name="Skipped">The files of a folder that are no web resources, relative to the folder.</param>
public sealed record WebResourceSource(string Path, string? Solution, IReadOnlyList<WebResourceFile> Files, IReadOnlyList<string> Skipped)
{
    /// <summary>Finds and reads the files to deploy.</summary>
    /// <param name="path">
    /// A folder, or a file in the format of <c>dv_sync.json</c>. For a folder that holds a
    /// <c>dv_sync.json</c>, and for <see langword="null"/>, which means the working directory,
    /// that file is read.
    /// </param>
    /// <param name="namePrefix">What the names of the files in a folder start with, such as <c>cts_/</c>, or <see langword="null"/>.</param>
    /// <param name="workingDirectory">The absolute path that <paramref name="path"/> is relative to.</param>
    /// <returns>The files.</returns>
    /// <exception cref="InputException">The path does not exist, or what it holds cannot be deployed.</exception>
    public static WebResourceSource Read(string? path, string? namePrefix, string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        var fullPath = path is null ? workingDirectory : System.IO.Path.GetFullPath(path, workingDirectory);
        var inFolder = System.IO.Path.Combine(fullPath, WebResourceConfig.FileName);
        var config = File.Exists(fullPath) ? fullPath : File.Exists(inFolder) ? inFolder : null;
        if (config is not null)
        {
            return namePrefix is null
                ? WebResourceConfig.Read(config)
                : throw new InputException($"A name prefix works only for a folder; '{config}' names its web resources itself.");
        }

        if (path is null)
        {
            throw new InputException(
                $"There is no {WebResourceConfig.FileName} in '{workingDirectory}'. Create one with 'dv webresource init', or pass the folder to deploy.");
        }

        return Directory.Exists(fullPath)
            ? WebResourceFolder.Read(fullPath, namePrefix)
            : throw new InputException($"'{fullPath}' does not exist.");
    }
}
