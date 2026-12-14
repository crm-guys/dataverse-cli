namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// Sends the stored server affinity cookies with every attempt of a request and stores the ones a
/// response sets. Dataverse pins a client to one server with <c>ARRAffinity</c> cookies; each dv
/// run is a new process, so without keeping them consecutive runs can land on different servers,
/// and a change made by one run is not always visible to the next.
/// </summary>
internal sealed class AffinityCookieHandler : DelegatingHandler
{
    private const string CookiePrefix = "ARRAffinity";

    private readonly AffinityStore _store;

    /// <summary>Creates the handler.</summary>
    /// <param name="store">Where the cookies are kept.</param>
    public AffinityCookieHandler(AffinityStore store) => _store = store;

    /// <summary>
    /// Merges the affinity cookies of <c>Set-Cookie</c> headers into stored cookies: a cookie of the
    /// same name is replaced, others are kept; cookies other than affinity cookies are ignored.
    /// </summary>
    /// <param name="stored">The stored <c>Cookie</c> header value, if any.</param>
    /// <param name="setCookies">The <c>Set-Cookie</c> header values of a response.</param>
    /// <returns>The new <c>Cookie</c> header value, or <see langword="null"/> when there are no affinity cookies.</returns>
    internal static string? Merge(string? stored, IEnumerable<string> setCookies)
    {
        var cookies = new List<KeyValuePair<string, string>>();
        foreach (var pair in (stored ?? string.Empty).Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            Add(cookies, pair);
        }

        foreach (var header in setCookies)
        {
            Add(cookies, header.Split(';', 2)[0].Trim());
        }

        return cookies.Count == 0 ? null : string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}"));
    }

    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var scope = DataverseRequest.GetConnection(request).AffinityScope;
        if (scope is null || request.RequestUri is null)
        {
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        var host = request.RequestUri.Host;
        var stored = _store.Get(scope, host);
        request.Headers.Remove("Cookie");
        if (stored is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", stored);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            && Merge(stored, setCookies) is { } merged
            && merged != stored)
        {
            _store.Set(scope, host, merged);
        }

        return response;
    }

    private static void Add(List<KeyValuePair<string, string>> cookies, string pair)
    {
        var separator = pair.IndexOf('=', StringComparison.Ordinal);
        if (separator <= 0 || !pair.StartsWith(CookiePrefix, StringComparison.Ordinal))
        {
            return;
        }

        var name = pair[..separator];
        var cookie = KeyValuePair.Create(name, pair[(separator + 1)..]);
        var index = cookies.FindIndex(c => c.Key == name);
        if (index < 0)
        {
            cookies.Add(cookie);
        }
        else
        {
            cookies[index] = cookie;
        }
    }
}
