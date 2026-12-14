namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Carries the connection of a request to the message handlers of the HTTP client.</summary>
internal static class DataverseRequest
{
    /// <summary>The request option that holds the connection the request belongs to.</summary>
    internal static readonly HttpRequestOptionsKey<DataverseConnection> Connection = new("CrmGuys.Dataverse.Connection");

    /// <summary>
    /// The request option that marks a request as long-running, such as creating a table, so that
    /// each attempt may take <see cref="DataverseClientOptions.LongRunningAttemptTimeout"/>.
    /// </summary>
    internal static readonly HttpRequestOptionsKey<bool> LongRunning = new("CrmGuys.Dataverse.LongRunning");

    /// <summary>Gets the connection of a request.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="InvalidOperationException">The request was not sent by a <see cref="DataverseClient"/>.</exception>
    internal static DataverseConnection GetConnection(HttpRequestMessage request) =>
        request.Options.TryGetValue(Connection, out var connection)
            ? connection
            : throw new InvalidOperationException("The request was not sent by a DataverseClient.");
}
