namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// A <c>.dvprofile</c> file: its content is a profile name, and it selects that profile for the
/// directory it is in and every directory below.
/// </summary>
/// <param name="Path">The absolute path of the file.</param>
/// <param name="ProfileName">The profile name the file contains.</param>
public sealed record LocalProfileFile(string Path, string ProfileName)
{
    /// <summary>The file name.</summary>
    public const string FileName = ".dvprofile";

    /// <summary>Finds the nearest file, looking in a directory and then in each of its parents.</summary>
    /// <param name="startDirectory">The absolute path of the directory to start in.</param>
    /// <returns>The nearest file, or <see langword="null"/> when there is none.</returns>
    /// <exception cref="ProfileException">The nearest file cannot be read or holds no valid profile name.</exception>
    public static LocalProfileFile? Find(string startDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        for (var directory = new DirectoryInfo(startDirectory); directory is not null; directory = directory.Parent)
        {
            var path = System.IO.Path.Combine(directory.FullName, FileName);
            if (File.Exists(path))
            {
                return Read(path);
            }
        }

        return null;
    }

    /// <summary>Writes a file that selects a profile for a directory, replacing an existing one.</summary>
    /// <param name="directory">The absolute path of the directory.</param>
    /// <param name="profileName">The profile name to write.</param>
    /// <returns>The written file.</returns>
    /// <exception cref="InputException"><paramref name="profileName"/> is not a valid profile name.</exception>
    /// <exception cref="ProfileException">The file cannot be written.</exception>
    public static LocalProfileFile Write(string directory, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Profiles.ProfileName.Validate(profileName);
        var path = System.IO.Path.Combine(directory, FileName);
        try
        {
            File.WriteAllText(path, profileName + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProfileException($"Cannot write {path}: {ex.Message}", ex);
        }

        return new LocalProfileFile(path, profileName);
    }

    private static LocalProfileFile Read(string path)
    {
        string name;
        try
        {
            name = File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProfileException($"Cannot read {path}: {ex.Message}", ex);
        }

        return Profiles.ProfileName.IsValid(name)
            ? new LocalProfileFile(path, name)
            : throw new ProfileException($"{path} must contain a profile name, but contains '{name}'.");
    }
}
