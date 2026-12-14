using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core;

/// <summary>
/// The root URL of a Dataverse environment, such as <c>https://contoso.crm4.dynamics.com</c>.
/// Two instances are equal when they address the same environment, regardless of how the
/// input was written. Serialises to JSON as its string form.
/// </summary>
[JsonConverter(typeof(EnvironmentUrlJsonConverter))]
public sealed record EnvironmentUrl
{
    private EnvironmentUrl(Uri root) => Root = root;

    /// <summary>
    /// Gets the environment root: https scheme, lower-case host, empty path, ending in a slash so
    /// relative paths resolve beneath it.
    /// </summary>
    public Uri Root { get; }

    /// <summary>Gets the OAuth scope that requests an access token for this environment.</summary>
    public string DefaultScope => $"{this}/.default";

    /// <summary>Gets the base address of the environment's Web API.</summary>
    public Uri WebApiBase => new(Root, "api/data/v9.2/");

    /// <summary>
    /// Parses an environment URL. A missing scheme means https; a path, query or fragment is
    /// dropped, so a URL copied from the browser's address bar is accepted.
    /// </summary>
    /// <param name="value">The URL or host name to parse.</param>
    /// <returns>The parsed environment URL.</returns>
    /// <exception cref="FormatException">
    /// <paramref name="value"/> is empty, not a URL, uses a scheme other than https, or carries
    /// user credentials.
    /// </exception>
    public static EnvironmentUrl Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var url, out var error)
            ? url
            : throw new FormatException(error);
    }

    /// <summary>Parses an environment URL without throwing on invalid input.</summary>
    /// <param name="value">The URL or host name to parse.</param>
    /// <param name="url">The parsed environment URL, or <see langword="null"/> when parsing fails.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is a valid environment URL.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, [NotNullWhen(true)] out EnvironmentUrl? url) =>
        TryParse(value, out url, out _);

    /// <summary>Returns the environment URL without a trailing slash.</summary>
    /// <returns>The scheme and authority, for example <c>https://contoso.crm4.dynamics.com</c>.</returns>
    public override string ToString() => Root.GetLeftPart(UriPartial.Authority);

    private static bool TryParse(string? value, [NotNullWhen(true)] out EnvironmentUrl? url, out string error)
    {
        url = null;
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            error = "An environment URL is required.";
            return false;
        }

        var candidate = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            error = $"'{trimmed}' is not a valid environment URL.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            error = $"'{trimmed}' must use https.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = $"'{trimmed}' must not contain user credentials.";
            return false;
        }

        url = new EnvironmentUrl(new Uri(uri.GetLeftPart(UriPartial.Authority) + "/"));
        error = string.Empty;
        return true;
    }
}
