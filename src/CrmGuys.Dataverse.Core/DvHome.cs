namespace CrmGuys.Dataverse.Core;

/// <summary>
/// The directory where <c>dv</c> keeps its per-user state, such as profiles. It never holds
/// secrets or tokens.
/// </summary>
public sealed class DvHome
{
    /// <summary>Creates a home rooted at the given directory.</summary>
    /// <param name="path">The directory; it is created on first write.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or not absolute.</exception>
    public DvHome(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!System.IO.Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("The dv home directory must be an absolute path.", nameof(path));
        }

        Path = path;
    }

    /// <summary>Gets the home of the current user: <c>.dv</c> in the user profile directory.</summary>
    public static DvHome ForCurrentUser =>
        new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dv"));

    /// <summary>Gets the absolute path of the directory.</summary>
    public string Path { get; }

    /// <summary>Gets the path of the file that stores all profiles and the default profile.</summary>
    public string ProfilesFile => System.IO.Path.Combine(Path, "profiles.json");
}
