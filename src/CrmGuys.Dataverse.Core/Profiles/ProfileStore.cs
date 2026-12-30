using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// Stores profiles and the name of the default profile in one JSON file in the dv home. Every
/// call reads the file and every change rewrites it whole, so separate processes see each other's
/// changes. Files of format 1, written before profiles could sign in, are read as profiles that
/// have not signed in; files of format 2, written before profiles had a label language, as
/// profiles that use the environment's base language. Every write uses format 3, or format 4 when a
/// profile is read-only: versions of dv that do not know the setting would ignore it, so they must
/// refuse the file.
/// </summary>
public sealed class ProfileStore
{
    private const int BaseFormat = 3;
    private const int ReadOnlyFormat = 4;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WriteReadOnlyOnlyWhenSet } },
    };

    private readonly string _path;

    /// <summary>Creates a store for the profiles file of a dv home.</summary>
    /// <param name="home">The dv home that holds the profiles file.</param>
    public ProfileStore(DvHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        _path = home.ProfilesFile;
    }

    /// <summary>Gets the name of the default profile, or <see langword="null"/> when none is set.</summary>
    /// <exception cref="ProfileException">The profiles file cannot be read.</exception>
    public string? DefaultProfileName => Load().DefaultProfile;

    /// <summary>Lists all profiles, ordered by name.</summary>
    /// <returns>The profiles; empty when none exist.</returns>
    /// <exception cref="ProfileException">The profiles file cannot be read.</exception>
    public IReadOnlyList<Profile> List() =>
        [.. Load().Profiles.OrderBy(p => p.Name, ProfileName.Comparer)];

    /// <summary>Finds a profile by name, ignoring case.</summary>
    /// <param name="name">The profile name.</param>
    /// <returns>The profile, or <see langword="null"/> when none has that name.</returns>
    /// <exception cref="ProfileException">The profiles file cannot be read.</exception>
    public Profile? Find(string name) => Find(Load(), name);

    /// <summary>Gets a profile by name, ignoring case.</summary>
    /// <param name="name">The profile name.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="ProfileException">No profile has that name, or the profiles file cannot be read.</exception>
    public Profile Get(string name) => Find(name) ?? throw NotFound(name);

    /// <summary>Adds a new profile.</summary>
    /// <param name="profile">The profile to add.</param>
    /// <exception cref="ProfileException">
    /// A profile with the same name exists, or the profiles file cannot be read or written.
    /// </exception>
    public void Add(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var document = Load();
        if (Find(document, profile.Name) is { } existing)
        {
            throw new ProfileException($"Profile '{existing.Name}' already exists.");
        }

        document.Profiles.Add(profile);
        Save(document);
    }

    /// <summary>Replaces an existing profile with a changed copy of the same name.</summary>
    /// <param name="profile">The changed profile.</param>
    /// <exception cref="ProfileException">
    /// No profile has that name, or the profiles file cannot be read or written.
    /// </exception>
    public void Update(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var document = Load();
        var index = document.Profiles.FindIndex(p => ProfileName.Comparer.Equals(p.Name, profile.Name));
        if (index < 0)
        {
            throw NotFound(profile.Name);
        }

        document.Profiles[index] = profile;
        Save(document);
    }

    /// <summary>Removes a profile; when it is the default, no default remains.</summary>
    /// <param name="name">The profile name.</param>
    /// <exception cref="ProfileException">
    /// No profile has that name, or the profiles file cannot be read or written.
    /// </exception>
    public void Remove(string name)
    {
        var document = Load();
        var profile = Find(document, name) ?? throw NotFound(name);
        document.Profiles.Remove(profile);
        if (ProfileName.Comparer.Equals(document.DefaultProfile, profile.Name))
        {
            document.DefaultProfile = null;
        }

        Save(document);
    }

    /// <summary>Makes a profile the default.</summary>
    /// <param name="name">The profile name.</param>
    /// <exception cref="ProfileException">
    /// No profile has that name, or the profiles file cannot be read or written.
    /// </exception>
    public void SetDefault(string name)
    {
        var document = Load();
        document.DefaultProfile = (Find(document, name) ?? throw NotFound(name)).Name;
        Save(document);
    }

    private static Profile? Find(ProfilesDocument document, string name) =>
        document.Profiles.Find(p => ProfileName.Comparer.Equals(p.Name, name));

    private static void WriteReadOnlyOnlyWhenSet(JsonTypeInfo type)
    {
        if (type.Type == typeof(Profile))
        {
            type.Properties.Single(p => p.Name == "readOnly").ShouldSerialize = (_, value) => value is true;
        }
    }

    private static ProfileException NotFound(string name) => new($"Profile '{name}' does not exist.");

    private ProfilesDocument Load()
    {
        string json;
        try
        {
            if (!File.Exists(_path))
            {
                return new ProfilesDocument();
            }

            json = File.ReadAllText(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProfileException($"Cannot read {_path}: {ex.Message}", ex);
        }

        ProfilesDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ProfilesDocument>(json, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or InputException)
        {
            throw Invalid(ex.Message, ex);
        }

        if (document is null)
        {
            throw Invalid("the file is empty.", null);
        }

        if (document.Version > ReadOnlyFormat)
        {
            throw new ProfileException(
                $"{_path} was written by a newer version of dv (format {document.Version}). Update dv to use it.");
        }

        var duplicate = document.Profiles.GroupBy(p => p.Name, ProfileName.Comparer).FirstOrDefault(g => g.Count() > 1);
        return duplicate is null ? document : throw Invalid($"profile '{duplicate.Key}' appears more than once.", null);
    }

    private void Save(ProfilesDocument document)
    {
        document.Version = document.Profiles.Exists(p => p.ReadOnly) ? ReadOnlyFormat : BaseFormat;
        document.Profiles.Sort((a, b) => ProfileName.Comparer.Compare(a.Name, b.Name));
        var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(document, JsonOptions));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            throw new ProfileException($"Cannot write {_path}: {ex.Message}", ex);
        }
    }

    private ProfileException Invalid(string reason, Exception? inner) =>
        inner is null
            ? new($"{_path} is not a valid profiles file: {reason}")
            : new($"{_path} is not a valid profiles file: {reason}", inner);

    private sealed class ProfilesDocument
    {
        public int Version { get; set; } = BaseFormat;

        public string? DefaultProfile { get; set; }

        public List<Profile> Profiles { get; set; } = [];
    }
}
