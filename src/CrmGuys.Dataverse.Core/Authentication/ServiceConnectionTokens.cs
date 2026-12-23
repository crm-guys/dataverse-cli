using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>Requests the short-lived tokens Azure DevOps issues for a service connection.</summary>
public sealed class ServiceConnectionTokens
{
    /// <summary>The name of the HTTP client that calls Azure DevOps.</summary>
    public const string HttpClientName = "CrmGuys.Dataverse.AzureDevOps";

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>Creates the service.</summary>
    /// <param name="httpClientFactory">Supplies the HTTP client named <see cref="HttpClientName"/>.</param>
    public ServiceConnectionTokens(IHttpClientFactory httpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>Requests a new token, which Entra accepts in place of a client secret.</summary>
    /// <param name="connection">The service connection.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The token.</returns>
    /// <exception cref="AuthenticationException">Azure DevOps cannot be reached or issued no token.</exception>
    public async Task<string> RequestAsync(ServiceConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var http = _httpClientFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri($"{connection.RequestUri.GetLeftPart(UriPartial.Path)}?api-version=7.1&serviceConnectionId={connection.Id}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // answer a rejected access token with 401 instead of a redirect to the sign-in page
        request.Headers.Add("X-TFS-FedAuthRedirect", "Suppress");
        request.Content = new ByteArrayContent([]);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        HttpStatusCode status;
        string body;
        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new AuthenticationException($"Azure DevOps cannot be reached to get a token for {connection}: {ex.Message}", ex);
        }

        if (status == HttpStatusCode.OK && ReadString(body, "oidcToken") is { } token)
        {
            return token;
        }

        // a stage that does not reference the service connection is reported in "value", other errors in "message"
        var reason = ReadString(body, "message") ?? ReadString(body, "value");
        var answer = $"HTTP {(int)status}{(reason is null ? string.Empty : $": {reason}")}";
        throw new AuthenticationException(status switch
        {
            HttpStatusCode.Unauthorized =>
                $"Azure DevOps rejected {EnvironmentVariables.SystemAccessToken} ({answer}). Map it from $(System.AccessToken) of the running job.",
            HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
                $"Azure DevOps refused a token for {connection} ({answer}). Check the ID in {EnvironmentVariables.ServiceConnectionId}, "
                + "that the service connection uses workload identity federation, that this pipeline may use it, "
                + "and that a task in the same stage references it by name.",
            _ => $"Azure DevOps issued no token for {connection} ({answer}).",
        });
    }

    private static string? ReadString(string json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
