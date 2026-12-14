namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// Decides which profile a command uses. The first of these that names a profile wins: the
/// explicit selection (the <c>--profile</c> option), the <c>DV_PROFILE</c> environment variable,
/// the nearest <c>.dvprofile</c> file, the default profile.
/// </summary>
public sealed class ProfileResolver
{
    /// <summary>The environment variable that selects a profile.</summary>
    public const string EnvironmentVariable = "DV_PROFILE";

    private readonly ProfileStore _store;

    /// <summary>Creates a resolver over a profile store.</summary>
    /// <param name="store">The store that holds the profiles.</param>
    public ProfileResolver(ProfileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Resolves the profile to use.</summary>
    /// <param name="selection">What the caller has to select a profile with.</param>
    /// <returns>The resolved profile, or <see langword="null"/> when nothing selects one.</returns>
    /// <exception cref="ProfileException">
    /// The winning source names a profile that does not exist, a <c>.dvprofile</c> file is invalid,
    /// or the profiles file cannot be read.
    /// </exception>
    public ResolvedProfile? Resolve(ProfileSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);

        if (!string.IsNullOrWhiteSpace(selection.ExplicitName))
        {
            return From(selection.ExplicitName.Trim(), ProfileSource.Option, null);
        }

        if (!string.IsNullOrWhiteSpace(selection.EnvironmentValue))
        {
            return From(selection.EnvironmentValue.Trim(), ProfileSource.EnvironmentVariable, null);
        }

        if (LocalProfileFile.Find(selection.WorkingDirectory) is { } file)
        {
            return From(file.ProfileName, ProfileSource.LocalFile, file.Path);
        }

        return _store.DefaultProfileName is { } defaultName
            ? From(defaultName, ProfileSource.Default, null)
            : null;
    }

    private ResolvedProfile From(string name, ProfileSource source, string? localFilePath)
    {
        var profile = _store.Find(name) ?? throw new ProfileException(
            $"Profile '{name}' does not exist; it was selected by {ResolvedProfile.Describe(source, localFilePath)}.");
        return new ResolvedProfile(profile, source, localFilePath);
    }
}

/// <summary>What a command has to select a profile with.</summary>
/// <param name="ExplicitName">The profile named on the command line, if any.</param>
/// <param name="EnvironmentValue">The value of <see cref="ProfileResolver.EnvironmentVariable"/>, if set.</param>
/// <param name="WorkingDirectory">The absolute path of the directory to look for <c>.dvprofile</c> from.</param>
public sealed record ProfileSelection(string? ExplicitName, string? EnvironmentValue, string WorkingDirectory);

/// <summary>Where a resolved profile was selected.</summary>
public enum ProfileSource
{
    /// <summary>The <c>--profile</c> option.</summary>
    Option,

    /// <summary>The <c>DV_PROFILE</c> environment variable.</summary>
    EnvironmentVariable,

    /// <summary>A <c>.dvprofile</c> file.</summary>
    LocalFile,

    /// <summary>The default profile.</summary>
    Default,
}

/// <summary>A profile together with where it was selected.</summary>
/// <param name="Profile">The profile.</param>
/// <param name="Source">Where the profile was selected.</param>
/// <param name="LocalFilePath">The <c>.dvprofile</c> file that selected it, when <paramref name="Source"/> is <see cref="ProfileSource.LocalFile"/>.</param>
public sealed record ResolvedProfile(Profile Profile, ProfileSource Source, string? LocalFilePath)
{
    /// <summary>Gets a short human-readable description of where the profile was selected.</summary>
    public string SourceDescription => Describe(Source, LocalFilePath);

    /// <summary>Describes a profile source for messages.</summary>
    /// <param name="source">The source.</param>
    /// <param name="localFilePath">The <c>.dvprofile</c> file, for <see cref="ProfileSource.LocalFile"/>.</param>
    /// <returns>A short description, such as <c>the default profile</c>.</returns>
    internal static string Describe(ProfileSource source, string? localFilePath) => source switch
    {
        ProfileSource.Option => "the --profile option",
        ProfileSource.EnvironmentVariable => $"the {ProfileResolver.EnvironmentVariable} environment variable",
        ProfileSource.LocalFile => localFilePath ?? LocalProfileFile.FileName,
        ProfileSource.Default => "the default profile",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };
}
