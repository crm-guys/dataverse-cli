using System.Collections.Concurrent;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// Keeps Dataverse's server affinity cookies across runs, one file per scope (normally a profile)
/// and host in the <c>affinity</c> directory of the dv home. Affinity only makes consecutive runs
/// more consistent, so a file that cannot be read or written is treated as absent rather than
/// failing the request.
/// </summary>
public sealed class AffinityStore
{
    /// <summary>
    /// The scope of runs configured by environment variables instead of a profile. It is not a valid
    /// profile name, so it never shares cookies with a profile.
    /// </summary>
    public const string EnvironmentScope = "_environment";

    private readonly string _directory;
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.Ordinal);

    /// <summary>Creates a store in a dv home.</summary>
    /// <param name="home">The dv home.</param>
    public AffinityStore(DvHome home)
    {
        ArgumentNullException.ThrowIfNull(home);
        _directory = Path.Combine(home.Path, "affinity");
    }

    /// <summary>Gets the stored cookies for a scope and host.</summary>
    /// <param name="scope">The scope: a profile name or <see cref="EnvironmentScope"/>.</param>
    /// <param name="host">The host the cookies belong to.</param>
    /// <returns>The value of a <c>Cookie</c> header, or <see langword="null"/> when none is stored.</returns>
    public string? Get(string scope, string host) => _cache.GetOrAdd(PathFor(scope, host), Read);

    /// <summary>Stores the cookies for a scope and host, replacing earlier ones.</summary>
    /// <param name="scope">The scope: a profile name or <see cref="EnvironmentScope"/>.</param>
    /// <param name="host">The host the cookies belong to.</param>
    /// <param name="cookies">The value of a <c>Cookie</c> header.</param>
    public void Set(string scope, string host, string cookies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cookies);
        var path = PathFor(scope, host);
        _cache[path] = cookies;
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, cookies);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Removes everything stored for a scope, for example when its profile is deleted.</summary>
    /// <param name="scope">The scope, normally a profile name.</param>
    /// <exception cref="IOException">The files cannot be deleted.</exception>
    public void Remove(string scope)
    {
        var directory = ScopeDirectory(scope);
        foreach (var key in _cache.Keys.Where(k => k.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            _cache.TryRemove(key, out _);
        }

        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string? Read(string path)
    {
        try
        {
            var value = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
            return value.Length > 0 ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string PathFor(string scope, string host)
    {
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new ArgumentException($"'{host}' is not a host name.", nameof(host));
        }

        return Path.Combine(ScopeDirectory(scope), host.ToLowerInvariant());
    }

    // profile names compare without case; one directory per name on every file system
    private string ScopeDirectory(string scope)
    {
        if (scope == EnvironmentScope)
        {
            return Path.Combine(_directory, EnvironmentScope);
        }

        if (!Profiles.ProfileName.IsValid(scope))
        {
            throw new ArgumentException($"'{scope}' is not a valid affinity scope.", nameof(scope));
        }

        return Path.Combine(_directory, scope.ToLowerInvariant());
    }
}
