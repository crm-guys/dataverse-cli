namespace CrmGuys.Dataverse.Core;

/// <summary>Reads the environment variables of the process, or of a substitute in tests.</summary>
public sealed class EnvironmentVariables
{
    /// <summary>Configures a run without a profile: the environment URL.</summary>
    public const string EnvironmentUrl = "DV_ENVIRONMENT_URL";

    /// <summary>Configures a run without a profile: the Entra tenant ID.</summary>
    public const string TenantId = "DV_TENANT_ID";

    /// <summary>Configures a run without a profile: the client ID of the app registration.</summary>
    public const string ClientId = "DV_CLIENT_ID";

    /// <summary>The client secret of client secret sign-in, with or without a profile.</summary>
    public const string ClientSecret = "DV_CLIENT_SECRET";

    /// <summary>Configures a run without a profile: the Azure DevOps service connection that replaces the client secret.</summary>
    public const string ServiceConnectionId = "DV_SERVICE_CONNECTION_ID";

    /// <summary>The access token of an Azure DevOps pipeline job, which the pipeline step has to map.</summary>
    public const string SystemAccessToken = "SYSTEM_ACCESSTOKEN";

    /// <summary>Set by Azure DevOps: where a pipeline job requests tokens for service connections.</summary>
    public const string SystemOidcRequestUri = "SYSTEM_OIDCREQUESTURI";

    private readonly Func<string, string?> _read;

    /// <summary>Creates the reader.</summary>
    /// <param name="read">Reads a variable; returns <see langword="null"/> when it is not set.</param>
    public EnvironmentVariables(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
    }

    /// <summary>Gets the value of a variable.</summary>
    /// <param name="name">The variable name.</param>
    /// <returns>The trimmed value, or <see langword="null"/> when the variable is not set or blank.</returns>
    public string? Get(string name)
    {
        var value = _read(name)?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
