namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Creates <see cref="DataverseClient"/> instances over the HTTP client registered for Dataverse.</summary>
public sealed class DataverseClientFactory
{
    /// <summary>The name of the HTTP client registered for Dataverse.</summary>
    public const string HttpClientName = "CrmGuys.Dataverse";

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>Creates the factory.</summary>
    /// <param name="httpClientFactory">Supplies the HTTP client registered for Dataverse.</param>
    public DataverseClientFactory(IHttpClientFactory httpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>Creates a client for a connection.</summary>
    /// <param name="connection">The environment, credential and affinity scope to use.</param>
    /// <returns>The client.</returns>
    public DataverseClient Create(DataverseConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var http = _httpClientFactory.CreateClient(HttpClientName);
        http.BaseAddress = connection.Environment.WebApiBase;
        return new DataverseClient(http, connection);
    }
}
