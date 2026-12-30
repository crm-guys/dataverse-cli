using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Core.Profiles;

/// <summary>
/// A named set of defaults for working with one Dataverse environment: the environment itself
/// and, optionally, the publisher and solution that commands use when none is given, and how it
/// signs in. A profile never holds secrets or tokens.
/// </summary>
public sealed record Profile
{
    /// <summary>Creates a profile without publisher and solution.</summary>
    /// <param name="name">The profile name; see <see cref="ProfileName"/> for the rules.</param>
    /// <param name="environment">The environment the profile works with.</param>
    /// <exception cref="InputException"><paramref name="name"/> is not a valid profile name.</exception>
    public Profile(string name, EnvironmentUrl environment)
    {
        ProfileName.Validate(name);
        ArgumentNullException.ThrowIfNull(environment);
        Name = name;
        Environment = environment;
    }

    /// <summary>Gets the profile name, unique among profiles regardless of case.</summary>
    public string Name { get; }

    /// <summary>Gets the environment the profile works with.</summary>
    public EnvironmentUrl Environment { get; }

    /// <summary>Gets the publisher used when a command needs one and none is given.</summary>
    public ProfilePublisher? Publisher { get; init; }

    /// <summary>Gets the solution used when a command needs one and none is given.</summary>
    public ProfileSolution? Solution { get; init; }

    /// <summary>
    /// Gets a value indicating whether dv refuses every change to the environment; a profile that
    /// does not say so allows changes. This protects against mistakes only: whoever can edit the
    /// profile can turn it off.
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>Gets how the profile signs in, or <see langword="null"/> before its first login.</summary>
    public ProfileAuth? Auth { get; init; }

    /// <summary>
    /// Gets the language code (LCID) of labels given without one, or <see langword="null"/> to use
    /// the environment's base language.
    /// </summary>
    /// <exception cref="InputException">The value set is not a language code.</exception>
    public int? Language
    {
        get;
        init
        {
            if (value is { } lcid)
            {
                LanguageCode.Validate(lcid);
            }

            field = value;
        }
    }
}

/// <summary>The publisher a profile refers to.</summary>
/// <param name="UniqueName">The publisher's unique name.</param>
/// <param name="Id">The publisher's ID in the environment.</param>
/// <param name="Prefix">The publisher's customization prefix.</param>
public sealed record ProfilePublisher(string UniqueName, Guid Id, string Prefix);

/// <summary>The solution a profile refers to.</summary>
/// <param name="UniqueName">The solution's unique name.</param>
/// <param name="Id">The solution's ID in the environment.</param>
public sealed record ProfileSolution(string UniqueName, Guid Id);
