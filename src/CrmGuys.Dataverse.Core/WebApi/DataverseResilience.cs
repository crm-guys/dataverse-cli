using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Timeout;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>
/// The retry rules of the Web API client. A 429 (service protection) means Dataverse did not
/// process the request, so it is retried for every method. Server errors, timeouts and network
/// failures may come after Dataverse processed the request, so they are retried only for methods
/// that are safe to repeat. Waits follow <c>Retry-After</c> when Dataverse sends it.
/// </summary>
internal static class DataverseResilience
{
    private static readonly HashSet<HttpMethod> IdempotentMethods =
        [HttpMethod.Get, HttpMethod.Head, HttpMethod.Options, HttpMethod.Put, HttpMethod.Delete];

    /// <summary>Adds the retry and the per-attempt timeout to a resilience pipeline.</summary>
    /// <param name="builder">The pipeline of the HTTP client.</param>
    /// <param name="options">The retry and timeout settings.</param>
    internal static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> builder, DataverseClientOptions options)
    {
        builder.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = options.MaxRetryAttempts,
            Delay = options.RetryDelay,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true,
            ShouldRetryAfterHeader = true,
            ShouldHandle = args => ValueTask.FromResult(ShouldRetry(args.Outcome, args.Context.GetRequestMessage()?.Method)),
        });
        builder.AddTimeout(new TimeoutStrategyOptions
        {
            TimeoutGenerator = args => ValueTask.FromResult(
                args.Context.GetRequestMessage()?.Options.TryGetValue(DataverseRequest.LongRunning, out var longRunning) == true && longRunning
                    ? options.LongRunningAttemptTimeout
                    : options.AttemptTimeout),
        });
    }

    /// <summary>Decides whether an attempt is retried.</summary>
    /// <param name="outcome">The answer or exception of the attempt.</param>
    /// <param name="method">The HTTP method of the request, if known.</param>
    /// <returns><see langword="true"/> when the request is sent again.</returns>
    internal static bool ShouldRetry(Outcome<HttpResponseMessage> outcome, HttpMethod? method)
    {
        if (outcome.Result?.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return true;
        }

        return method is not null && IdempotentMethods.Contains(method) && HttpClientResiliencePredicates.IsTransient(outcome);
    }
}
