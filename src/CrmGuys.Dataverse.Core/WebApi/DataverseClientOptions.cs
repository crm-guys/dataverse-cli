namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Retry and timeout settings of the Web API client.</summary>
public sealed class DataverseClientOptions
{
    /// <summary>Gets or sets how often a failed request is retried at most. Defaults to 5.</summary>
    public int MaxRetryAttempts { get; set; } = 5;

    /// <summary>
    /// Gets or sets the delay before the first retry when the answer has no <c>Retry-After</c>
    /// header; it doubles with every further retry. Defaults to 2 seconds.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets how long one attempt may take before it is abandoned. Defaults to 2 minutes.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Gets or sets how long one attempt of a long-running request may take, such as creating or
    /// deleting a table, which Dataverse can take minutes to finish. Defaults to 10 minutes.
    /// </summary>
    public TimeSpan LongRunningAttemptTimeout { get; set; } = TimeSpan.FromMinutes(10);
}
