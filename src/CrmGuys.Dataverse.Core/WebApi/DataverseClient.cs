using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Profiles;
using Polly.Timeout;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// Sends requests to the Web API of one environment. Paths are relative to the Web API base
/// address, for example <c>solutions?$select=uniquename</c>. Every failure surfaces as a
/// <see cref="DataverseException"/>; errors of the credential propagate unchanged. On a connection
/// of a read-only profile, every request that could change something fails with a
/// <see cref="ReadOnlyProfileException"/> and is not sent.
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
    public Task<T> GetAsync<T>(string path, CancellationToken cancellationToken) => GetAsync<T>(path, null, cancellationToken);

    /// <summary>Reads one resource, sending extra request headers such as <c>Prefer</c>.</summary>
    /// <typeparam name="T">The type to read the JSON body into.</typeparam>
    /// <param name="path">The path relative to the Web API.</param>
    /// <param name="headers">Extra request headers, or <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The resource.</returns>
    /// <exception cref="DataverseException">The request failed or the body is not the expected JSON.</exception>
    public async Task<T> GetAsync<T>(string path, IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Relative(path));
        AddHeaders(request, headers);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a collection, following <c>@odata.nextLink</c> until the last page.</summary>
    /// <typeparam name="T">The type to read each item into.</typeparam>
    /// <param name="path">The path relative to the Web API.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The items of all pages.</returns>
    /// <exception cref="DataverseException">A request failed or a body is not the expected JSON.</exception>
    public Task<IReadOnlyList<T>> GetCollectionAsync<T>(string path, CancellationToken cancellationToken) =>
        GetCollectionAsync<T>(path, null, null, cancellationToken);

    /// <summary>
    /// Reads a collection, following <c>@odata.nextLink</c> until the last page or until enough
    /// items are read, sending extra request headers with every page.
    /// </summary>
    /// <typeparam name="T">The type to read each item into.</typeparam>
    /// <param name="path">The path relative to the Web API.</param>
    /// <param name="headers">Extra request headers, such as <c>Prefer</c>, or <see langword="null"/> for none.</param>
    /// <param name="maxItems">The most items to return, or <see langword="null"/> for all.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The items of all pages read, at most <paramref name="maxItems"/>.</returns>
    /// <exception cref="DataverseException">A request failed or a body is not the expected JSON.</exception>
    public async Task<IReadOnlyList<T>> GetCollectionAsync<T>(
        string path,
        IReadOnlyDictionary<string, string>? headers,
        int? maxItems,
        CancellationToken cancellationToken)
    {
        var items = new List<T>();
        var next = Relative(path);
        while (next is not null && (maxItems is null || items.Count < maxItems))
        {
            var page = await GetAsync<CollectionPage<T>>(next.OriginalString, headers, cancellationToken).ConfigureAwait(false);
            items.AddRange(page.Value);
            next = page.NextLink is null ? null : SameEnvironment(page.NextLink);
        }

        if (maxItems is { } max && items.Count > max)
        {
            items.RemoveRange(max, items.Count - max);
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

    /// <summary>
    /// Replaces a metadata item, such as a column definition, with the body given. Dataverse
    /// changes metadata only this way: the body must hold every property, also those that stay.
    /// </summary>
    /// <param name="path">The item, such as <c>EntityDefinitions(&lt;id&gt;)/Attributes(&lt;id&gt;)</c>, relative to the Web API.</param>
    /// <param name="definition">The whole definition, serialized as JSON.</param>
    /// <param name="headers">Extra request headers, such as <c>MSCRM.MergeLabels</c>, or <see langword="null"/> for none.</param>
    /// <param name="longRunning">Whether the request may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>, as metadata changes do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when Dataverse accepted the definition.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task ReplaceAsync(
        string path,
        object definition,
        IReadOnlyDictionary<string, string>? headers,
        bool longRunning,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, Relative(path))
        {
            Content = JsonContent.Create(definition, options: JsonOptions),
        };
        AddHeaders(request, headers);
        request.Options.Set(DataverseRequest.LongRunning, longRunning);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a record or metadata item without reading it back, and returns the ID Dataverse
    /// reports in the <c>OData-EntityId</c> header.
    /// </summary>
    /// <param name="path">The entity set or metadata collection, relative to the Web API.</param>
    /// <param name="record">The values to create, serialized as JSON.</param>
    /// <param name="headers">Extra request headers, such as <c>MSCRM.SolutionUniqueName</c>, or <see langword="null"/> for none.</param>
    /// <param name="longRunning">Whether the request may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>, as metadata changes do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The ID of the created item.</returns>
    /// <exception cref="DataverseException">The request failed or the answer names no created item.</exception>
    public async Task<Guid> CreateForIdAsync(
        string path,
        object record,
        IReadOnlyDictionary<string, string>? headers,
        bool longRunning,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Relative(path))
        {
            Content = JsonContent.Create(record, options: JsonOptions),
        };
        AddHeaders(request, headers);
        request.Options.Set(DataverseRequest.LongRunning, longRunning);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.Headers.TryGetValues("OData-EntityId", out var values) && TryReadId(values.FirstOrDefault(), out var id)
            ? id
            : throw new DataverseException(response.StatusCode, null, "Dataverse did not report the ID of the created item.");
    }

    /// <summary>Calls an unbound action and reads its response.</summary>
    /// <typeparam name="T">The type to read the response body into.</typeparam>
    /// <param name="action">The action name, such as <c>AddSolutionComponent</c>.</param>
    /// <param name="parameters">The parameters of the action, serialized as JSON.</param>
    /// <param name="longRunning">Whether the request may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>, as metadata changes do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The response of the action.</returns>
    /// <exception cref="DataverseException">The request failed or the body is not the expected JSON.</exception>
    public async Task<T> InvokeAsync<T>(string action, object parameters, bool longRunning, CancellationToken cancellationToken)
    {
        using var response = await PostActionAsync(action, parameters, longRunning, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Calls an unbound action that answers without a body, such as <c>PublishXml</c>.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="parameters">The parameters of the action, serialized as JSON.</param>
    /// <param name="longRunning">Whether the request may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>, as metadata changes do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the action is done.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task InvokeAsync(string action, object parameters, bool longRunning, CancellationToken cancellationToken)
    {
        using var response = await PostActionAsync(action, parameters, longRunning, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes a record or metadata item.</summary>
    /// <param name="path">The item, such as <c>EntityDefinitions(&lt;id&gt;)</c>, relative to the Web API.</param>
    /// <param name="longRunning">Whether the request may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>, as metadata changes do.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the item is deleted.</returns>
    /// <exception cref="DataverseException">The request failed, for example because the item does not exist.</exception>
    public async Task DeleteAsync(string path, bool longRunning, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Relative(path));
        request.Options.Set(DataverseRequest.LongRunning, longRunning);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs several writes in one database transaction: either all of them are applied or none.
    /// </summary>
    /// <param name="operations">The writes, in order; at most <see cref="ChangeSet.MaxOperations"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when every write is applied.</returns>
    /// <exception cref="DataverseException">
    /// A write failed and nothing was applied, or no answer came, in which case the writes may have been applied.
    /// </exception>
    internal async Task ExecuteChangeSetAsync(IReadOnlyList<ChangeSetOperation> operations, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfZero(operations.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(operations.Count, ChangeSet.MaxOperations);
        using var request = new HttpRequestMessage(HttpMethod.Post, Relative("$batch"))
        {
            Content = ChangeSet.CreateContent(operations, Connection.Environment.WebApiBase),
        };
        request.Options.Set(DataverseRequest.LongRunning, true);
        using var response = await SendAsync(request, cancellationToken, operations).ConfigureAwait(false);
    }

    private static void AddHeaders(HttpRequestMessage request, IReadOnlyDictionary<string, string>? headers)
    {
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }
    }

    // the header holds the URL of the item, ending in its id in parentheses
    private static bool TryReadId(string? entityId, out Guid id)
    {
        id = Guid.Empty;
        var open = entityId?.LastIndexOf('(') ?? -1;
        return open >= 0
            && entityId!.EndsWith(')')
            && Guid.TryParse(entityId.AsSpan(open + 1, entityId.Length - open - 2), out id);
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

    private async Task<HttpResponseMessage> PostActionAsync(string action, object parameters, bool longRunning, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Relative(action))
        {
            Content = JsonContent.Create(parameters, options: JsonOptions),
        };
        request.Options.Set(DataverseRequest.LongRunning, longRunning);
        return await SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        IReadOnlyList<ChangeSetOperation>? changeSet = null)
    {
        if (Connection.ReadOnlyProfile is { } profile && request.Method != HttpMethod.Get)
        {
            throw new ReadOnlyProfileException(profile, Connection.Environment);
        }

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
            throw await DataverseException.FromResponseAsync(response, changeSet, cancellationToken).ConfigureAwait(false);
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
