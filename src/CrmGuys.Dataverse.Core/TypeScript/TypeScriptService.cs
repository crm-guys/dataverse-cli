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
            return Write(settings.Output, files, preview) with { Language = language, Tables = environment.Tables.Count };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot write to '{settings.Output}': {ex.Message}", ex);
        }
    }

    private static TypeScriptResult Write(string output, IReadOnlyDictionary<string, string> files, bool preview)
    {
        var created = new List<string>();
        var updated = new List<string>();
        foreach (var (name, content) in files)
        {
            var path = Path.GetFullPath(name, output);
            var exists = File.Exists(path);

            // Git may have changed the line endings
            if (exists && File.ReadAllText(path).ReplaceLineEndings("\n") == content)
            {
                continue;
            }

            (exists ? updated : created).Add(name);
            if (!preview)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
            }
        }

        var deleted = OwnFolders
            .Select(folder => Path.Combine(output, folder))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.d.ts", SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(output, path).Replace('\\', '/'))
            .Where(name => !files.ContainsKey(name))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (!preview)
        {
            foreach (var name in deleted)
            {
                File.Delete(Path.GetFullPath(name, output));
            }
        }

        return new TypeScriptResult(output, 0, 0, created, updated, deleted, files.Count - created.Count - updated.Count);
    }
}

/// <summary>What generating declarations changed, or would change.</summary>
/// <param name="Output">The absolute path of the folder.</param>
/// <param name="Language">The language code of form names and choice labels.</param>
/// <param name="Tables">How many tables have declarations.</param>
/// <param name="Created">The new files, relative to the folder.</param>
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
