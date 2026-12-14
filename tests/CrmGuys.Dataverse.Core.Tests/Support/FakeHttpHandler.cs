using System.Net;
using System.Text;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>Answers requests from a queue of scripted responses and records every request it gets.</summary>
public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Queue<(TimeSpan Delay, Func<HttpRequestMessage, HttpResponseMessage> Respond)> _responses = new();
    private readonly List<RecordedRequest> _requests = [];
    private readonly Lock _lock = new();

    /// <summary>Gets or sets the clock that stamps recorded requests.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public FakeHttpHandler Respond(HttpStatusCode status, string? json = null, Action<HttpResponseMessage>? configure = null) =>
        RespondAfter(TimeSpan.Zero, status, json, configure);

    /// <summary>Answers after a delay on <see cref="Clock"/>, unless the request is cancelled first.</summary>
    public FakeHttpHandler RespondAfter(TimeSpan delay, HttpStatusCode status, string? json = null, Action<HttpResponseMessage>? configure = null)
    {
        _responses.Enqueue((delay, _ =>
        {
            var response = new HttpResponseMessage(status);
            if (json is not null)
            {
                response.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            configure?.Invoke(response);
            return response;
        }));
        return this;
    }

    public FakeHttpHandler Fail(Exception exception)
    {
        _responses.Enqueue((TimeSpan.Zero, _ => throw exception));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers
            .Concat(request.Content?.Headers.AsEnumerable() ?? [])
            .ToDictionary(h => h.Key, h => string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);
        (TimeSpan Delay, Func<HttpRequestMessage, HttpResponseMessage> Respond) next;
        lock (_lock)
        {
            _requests.Add(new RecordedRequest(request.Method, request.RequestUri!, headers, body, Clock.GetUtcNow()));
            next = _responses.Count > 0
                ? _responses.Dequeue()
                : throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        }

        if (next.Delay > TimeSpan.Zero)
        {
            await Task.Delay(next.Delay, Clock, cancellationToken);
        }

        var response = next.Respond(request);
        response.RequestMessage = request;
        return response;
    }
}

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string? Body, DateTimeOffset At)
{
    public string? Header(string name) => Headers.GetValueOrDefault(name);
}
