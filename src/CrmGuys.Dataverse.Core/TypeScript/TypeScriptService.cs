using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>
/// Generates TypeScript declarations for the tables, forms and choices of an environment. Folders,
/// files and type names are those of XrmDefinitelyTyped.
/// </summary>
public sealed class TypeScriptService
{
    // only dv writes to these folders; other files next to them belong to the project
    private static readonly string[] OwnFolders = ["Form", "Web", "_internal"];

    private readonly EnvironmentReader _reader;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public TypeScriptService(DataverseClient client)
        : this(new EnvironmentReader(client))
    {
        ArgumentNullException.ThrowIfNull(client);
    }

    /// <summary>Creates the service with its own reader.</summary>
    /// <param name="reader">Reads the environment.</param>
    internal TypeScriptService(EnvironmentReader reader) => _reader = reader;

    /// <summary>Generates the declarations and writes the files that changed.</summary>
    /// <param name="settings">What to generate, and where to.</param>
    /// <param name="preview">Whether to only work out which files would change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>Which files changed.</returns>
    /// <exception cref="InputException">The settings are wrong, or a file cannot be read or written.</exception>
    /// <exception cref="DataverseException">A solution does not exist, or a request failed.</exception>
    public async Task<TypeScriptResult> GenerateAsync(TypeScriptSettings settings, bool preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var (language, environment) = await _reader.ReadAsync(settings, cancellationToken).ConfigureAwait(false);
        var files = TypeScriptGenerator.Generate(environment, settings);
        try
        {
            return Write(settings, files, preview) with { Language = language, Tables = environment.Tables.Count };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot write the files: {ex.Message}", ex);
        }
    }

    private static TypeScriptResult Write(TypeScriptSettings settings, IReadOnlyDictionary<string, string> declarations, bool preview)
    {
        var files = declarations.Select(f => (Path: Path.GetFullPath(f.Key, settings.Output), Content: f.Value)).Concat(Libraries(settings)).ToList();
        var created = new List<string>();
        var updated = new List<string>();
        foreach (var (path, content) in files)
        {
            var exists = File.Exists(path);

            // Git may have changed the line endings
            if (exists && File.ReadAllText(path).ReplaceLineEndings("\n") == content)
            {
                continue;
            }

            (exists ? updated : created).Add(Name(path));
            if (!preview)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
            }
        }

        var written = files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = OwnFolders
            .Select(folder => Path.Combine(settings.Output, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.d.ts", SearchOption.AllDirectories))
            .Where(path => !written.Contains(path))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (!preview)
        {
            gone.ForEach(File.Delete);
        }

        return new TypeScriptResult(settings.Output, 0, 0, created, updated, [.. gone.Select(Name)], files.Count - created.Count - updated.Count);

        string Name(string path) => Path.GetRelativePath(settings.Directory, path).Replace('\\', '/');
    }

    private static IEnumerable<(string Path, string Content)> Libraries(TypeScriptSettings settings)
    {
        foreach (var (name, content) in TypeScriptFiles.Read("lib"))
        {
            if ((name.EndsWith(".ts", StringComparison.Ordinal) ? settings.TsLib : settings.JsLib) is not { } folder)
            {
                continue;
            }

            yield return (Path.Combine(folder, name), content);

            // forms load the library by its name, so a project that has this one keeps it
            var promise = Path.Combine(folder, TypeScriptFiles.PromiseLibrary);
            if (name == TypeScriptFiles.MinifiedLibrary && File.Exists(promise))
            {
                yield return (promise, content);
            }
        }
    }
}

/// <summary>What generating declarations changed, or would change.</summary>
/// <param name="Output">The absolute path of the folder for the declarations.</param>
/// <param name="Language">The language code of form names and choice labels.</param>
/// <param name="Tables">How many tables have declarations.</param>
/// <param name="Created">The new files, relative to the project's folder.</param>
/// <param name="Updated">The changed files.</param>
/// <param name="Deleted">The files of tables, forms and choices that are no longer generated.</param>
/// <param name="Unchanged">How many files stay as they are.</param>
public sealed record TypeScriptResult(
    string Output,
    int Language,
    int Tables,
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Updated,
    IReadOnlyList<string> Deleted,
    int Unchanged);
