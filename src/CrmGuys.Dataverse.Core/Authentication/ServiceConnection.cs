namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>
/// An Azure DevOps service connection with workload identity federation, and what a pipeline run
/// needs to request a token for it.
/// </summary>
public sealed class ServiceConnection
{
    private ServiceConnection(Guid id, Uri requestUri, string accessToken)
    {
        Id = id;
        RequestUri = requestUri;
        AccessToken = accessToken;
    }

    /// <summary>Gets the ID of the service connection.</summary>
    public Guid Id { get; }

    /// <summary>Gets the address where Azure DevOps issues tokens for this run.</summary>
    public Uri RequestUri { get; }

    /// <summary>Gets the access token of the pipeline job.</summary>
    public string AccessToken { get; }

    /// <summary>Reads the service connection from the environment variables of a pipeline run.</summary>
    /// <param name="variables">The environment variables.</param>
    /// <returns>The service connection.</returns>
    /// <exception cref="ConfigurationException">A variable is missing or invalid.</exception>
    public static ServiceConnection FromVariables(EnvironmentVariables variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        if (!Guid.TryParse(variables.Get(EnvironmentVariables.ServiceConnectionId), out var id) || id == Guid.Empty)
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.ServiceConnectionId} must be the ID of an Azure DevOps service connection (a GUID), not its name.",
                [EnvironmentVariables.ServiceConnectionId]);
        }

        var accessToken = variables.Get(EnvironmentVariables.SystemAccessToken);
        var requestUri = variables.Get(EnvironmentVariables.SystemOidcRequestUri);
        var missing = new List<string>();
        var mapping = string.Empty;
        if (accessToken is null)
        {
            missing.Add(EnvironmentVariables.SystemAccessToken);
            mapping += $"\n  {EnvironmentVariables.SystemAccessToken}: $(System.AccessToken)";
        }

        if (requestUri is null)
        {
            missing.Add(EnvironmentVariables.SystemOidcRequestUri);
            mapping += $"\n  {EnvironmentVariables.SystemOidcRequestUri}: $(System.OidcRequestUri)";
        }

        if (missing.Count > 0)
        {
            throw new ConfigurationException(
                $"Signing in with a service connection works only in an Azure DevOps pipeline and needs {string.Join(" and ", missing)}. "
                + $"Map it under 'env' of the pipeline step:{mapping}",
                missing);
        }

        // the job's access token is sent to this address
        if (!Uri.TryCreate(requestUri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.SystemOidcRequestUri} is not an https address. Azure DevOps sets it in every pipeline job; do not set it to another value.",
                [EnvironmentVariables.SystemOidcRequestUri]);
        }

        return new ServiceConnection(id, uri, accessToken!);
    }

    /// <summary>Describes the service connection without the access token.</summary>
    /// <returns>The ID.</returns>
    public override string ToString() => $"service connection {Id}";
}
