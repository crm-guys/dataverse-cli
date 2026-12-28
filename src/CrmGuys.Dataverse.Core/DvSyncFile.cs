using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core;

/// <summary>
/// The file <c>dv_sync.json</c>, which keeps in a repository what a project deploys and generates.
/// Comments and trailing commas are allowed.
/// </summary>
public static class DvSyncFile
{
    /// <summary>The usual name of the file.</summary>
    public const string Name = "dv_sync.json";

    /// <summary>Gets how the file is read and written.</summary>
    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Finds the file a path stands for.</summary>
    /// <param name="path">The file, the folder that holds it, or <see langword="null"/> for the working directory.</param>
    /// <param name="workingDirectory">The absolute path that <paramref name="path"/> is relative to.</param>
    /// <returns>The absolute path of the file, or <see langword="null"/> when there is none.</returns>
    internal static string? Find(string? path, string workingDirectory)
    {
        var fullPath = path is null ? workingDirectory : Path.GetFullPath(path, workingDirectory);
        var inFolder = Path.Combine(fullPath, Name);
        return File.Exists(fullPath) ? fullPath : File.Exists(inFolder) ? inFolder : null;
    }

    /// <summary>Reads a file.</summary>
    /// <typeparam name="T">The type that holds the wanted sections.</typeparam>
    /// <param name="path">The absolute path.</param>
    /// <returns>The content, or <see langword="null"/> when the file holds only <c>null</c>.</returns>
    /// <exception cref="InputException">The file cannot be read or is no valid JSON.</exception>
    internal static T? Read<T>(string path)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new InputException($"Cannot read '{path}': {ex.Message}", ex);
        }
    }

    /// <summary>Writes a file.</summary>
    /// <param name="path">The absolute path.</param>
    /// <param name="content">The content, serialized as JSON.</param>
    /// <exception cref="InputException">The file cannot be written.</exception>
    internal static void Write(string path, object content)
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(content, JsonOptions) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot write '{path}': {ex.Message}", ex);
        }
    }
}
