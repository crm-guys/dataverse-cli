using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>Reads web resources.</summary>
public sealed class WebResourceService
{
    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public WebResourceService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Finds a web resource by name.</summary>
    /// <param name="name">The name, such as <c>cts_/scripts/main.js</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The web resource, or <see langword="null"/> when none has that name.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<WebResource?> FindAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var path = $"webresourceset?$select=webresourceid,name&$filter=name eq {ODataLiteral.String(name)}";
        var records = await _client.GetCollectionAsync<WebResourceRecord>(path, cancellationToken).ConfigureAwait(false);
        return records.Count == 0 ? null : new WebResource(records[0].Id, records[0].Name);
    }

    /// <summary>Gets a web resource by name.</summary>
    /// <param name="name">The name, such as <c>cts_/scripts/main.js</c>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The web resource.</returns>
    /// <exception cref="DataverseException">No web resource has that name, or the request failed.</exception>
    public async Task<WebResource> GetAsync(string name, CancellationToken cancellationToken) =>
        await FindAsync(name, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Web resource '{name}' does not exist in {_client.Connection.Environment}.");

    private sealed class WebResourceRecord
    {
        [JsonPropertyName("webresourceid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }
}

/// <summary>A web resource in a Dataverse environment.</summary>
/// <param name="Id">The web resource ID.</param>
/// <param name="Name">The name, such as <c>cts_/scripts/main.js</c>.</param>
public sealed record WebResource(Guid Id, string Name);
