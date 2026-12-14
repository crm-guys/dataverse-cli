namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>Parses client IDs of app registrations, including the aliases of well-known apps.</summary>
public static class ClientIds
{
    /// <summary>The alias of <see cref="SdkSample"/>.</summary>
    public const string SdkSampleAlias = "sdk-sample";

    /// <summary>
    /// The client ID that Microsoft's Dataverse SDK uses when none is given; a public client app that
    /// many tenants have approved.
    /// </summary>
    public static readonly Guid SdkSample = new("51f81489-12ee-4a9e-aaae-a2591f45987d");

    /// <summary>Parses a client ID for interactive sign-in: a GUID or an alias.</summary>
    /// <param name="value">The GUID or alias.</param>
    /// <returns>The client ID.</returns>
    /// <exception cref="InputException"><paramref name="value"/> is neither a GUID nor an alias.</exception>
    public static Guid ParseForInteractive(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim();
        if (string.Equals(trimmed, SdkSampleAlias, StringComparison.OrdinalIgnoreCase))
        {
            return SdkSample;
        }

        return Guid.TryParse(trimmed, out var id) && id != Guid.Empty
            ? id
            : throw new InputException($"'{value}' is not a client ID: use the GUID of an app registration, or '{SdkSampleAlias}'.");
    }

    /// <summary>
    /// Parses the client ID of an app's own registration, for client secret sign-in. Aliases and the
    /// client IDs they stand for are refused: a client secret belongs to one app registration.
    /// </summary>
    /// <param name="value">The GUID.</param>
    /// <returns>The client ID.</returns>
    /// <exception cref="InputException"><paramref name="value"/> is not a GUID, or is an alias or the client ID of one.</exception>
    public static Guid ParseOwnApp(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim();
        if (string.Equals(trimmed, SdkSampleAlias, StringComparison.OrdinalIgnoreCase)
            || (Guid.TryParse(trimmed, out var parsed) && parsed == SdkSample))
        {
            throw new InputException(
                $"Client secret sign-in needs the client ID of your own app registration; '{trimmed}' is Microsoft's Dataverse SDK sample, which has no secret of yours.");
        }

        return Guid.TryParse(trimmed, out var id) && id != Guid.Empty
            ? id
            : throw new InputException($"'{value}' is not a client ID: use the GUID of your app registration.");
    }

    /// <summary>Gets the alias of a client ID.</summary>
    /// <param name="clientId">The client ID.</param>
    /// <returns>The alias, or <see langword="null"/> when the client ID has none.</returns>
    public static string? AliasOf(Guid clientId) => clientId == SdkSample ? SdkSampleAlias : null;
}
