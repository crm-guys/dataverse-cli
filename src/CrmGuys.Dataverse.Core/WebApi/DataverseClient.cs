using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Polly.Timeout;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// Sends requests to the Web API of one environment. Paths are relative to the Web API base
/// address, for example <c>solutions?$select=uniquename</c>. Every failure surfaces as a
/// <see cref="DataverseException"/>; errors of the credential propagate unchanged.
/// </summary>
public sealed class DataverseClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly MediaTypeWithQualityHeaderValue Json = new("application/json");

    private readonly HttpClient _http;

    /// <summary>Creates a client over an HTTP client whose base address is the environment's Web API.</summary>
    /// <param name="http">The HTTP client, configured by <see cref="ServiceCollectionExtensions.AddDataverseWebApi"/>.</param>
    /// <param name="connection">The connection the requests belong to.</param>
    internal DataverseClient(HttpClient http, DataverseConnection connection)
    {
        _http = http;
        Connection = connection;
    }

    /// <summary>Gets the connection the client sends requests with.</summary>
    public DataverseConnection Connection { get; }

    /// <summary>Reads one resource.</summary>
    /// <typeparam name="T">The type to read the JSON body into.</typeparam>
    /// <param name="path">The path relative to the Web API.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The resource.</returns>
    /// <exception cref="DataverseException">The request failed or the body is not the expected JSON.</exception>
    public async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Relative(path));
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a collection, following <c>@odata.nextLink</c> until the last page.</summary>
    /// <typeparam name="T">The type to read each item into.</typeparam>
    /// <param name="path">The path relative to the Web API.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The items of all pages.</returns>
    /// <exception cref="DataverseException">A request failed or a body is not the expected JSON.</exception>
    public async Task<IReadOnlyList<T>> GetCollectionAsync<T>(string path, CancellationToken cancellationToken)
    {
        var items = new List<T>();
        var next = Relative(path);
        while (next is not null)
        {
            var page = await GetAsync<CollectionPage<T>>(next.OriginalString, cancellationToken).ConfigureAwait(false);
            items.AddRange(page.Value);
            next = page.NextLink is null ? null : SameEnvironment(page.NextLink);
        }

        return items;
    }

    /// <summary>Creates a record and reads it back from the same request.</summary>
    /// <typeparam name="T">The type to read the created record into.</typeparam>
    /// <param name="path">The entity set, optionally with <c>$select</c>, relative to the Web API.</param>
    /// <param name="record">The column values of the record, serialized as JSON.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The created record.</returns>
    /// <exception cref="DataverseException">The request failed or the body is not the expected JSON.</exception>
    public async Task<T> CreateAsync<T>(string path, object record, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Relative(path))
        {
            Content = JsonContent.Create(record, options: JsonOptions),
        };
        request.Headers.Add("Prefer", "return=representation");
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Changes columns of an existing record; never creates one.</summary>
    /// <param name="path">The record, such as <c>solutions(&lt;id&gt;)</c>, relative to the Web API.</param>
    /// <param name="changes">The changed column values, serialized as JSON.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the record is changed.</returns>
    /// <exception cref="DataverseException">The request failed, for example because the record does not exist.</exception>
    public async Task UpdateAsync(string path, object changes, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, Relative(path))
        {
            Content = JsonContent.Create(changes, options: JsonOptions),
        };
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Any);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static Uri Relative(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Uri.TryCreate(path, UriKind.Relative, out var uri) && !path.StartsWith('/')
            ? uri
            : throw new ArgumentException($"'{path}' must be a path relative to the Web API.", nameof(path));
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false)
                ?? throw new DataverseException(response.StatusCode, null, "Dataverse answered with an empty body.");
        }
        catch (JsonException ex)
        {
            throw new DataverseException($"Dataverse answered with unexpected JSON: {ex.Message}", ex);
        }
    }

    // a next link must not send the token to another host
    private Uri SameEnvironment(Uri nextLink)
    {
        var baseAddress = Connection.Environment.WebApiBase;
        return nextLink.IsAbsoluteUri
            && Uri.Compare(nextLink, baseAddress, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            && baseAddress.IsBaseOf(nextLink)
                ? baseAddress.MakeRelativeUri(nextLink)
                : throw new DataverseException($"Dataverse answered with a next link outside the environment: {nextLink}");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Options.Set(DataverseRequest.Connection, Connection);
        request.Headers.Accept.Add(Json);
        request.Headers.Add("OData-MaxVersion", "4.0");
        request.Headers.Add("OData-Version", "4.0");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new DataverseException($"Cannot reach {Connection.Environment}: {ex.Message}", ex);
        }
        catch (TimeoutRejectedException ex)
        {
            throw new DataverseException($"{Connection.Environment} did not answer in time.", ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await DataverseException.FromResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class CollectionPage<T>
    {
        [JsonPropertyName("value")]
        public List<T> Value { get; set; } = [];

        [JsonPropertyName("@odata.nextLink")]
        public Uri? NextLink { get; set; }
    }
}
