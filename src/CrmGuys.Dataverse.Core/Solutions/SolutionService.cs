using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>Reads and creates solutions and changes their versions.</summary>
public sealed class SolutionService
{
    private const string Columns = "solutionid,uniquename,friendlyname,version,ismanaged,description";
    private const string Query = $"$select={Columns}&$expand=publisherid($select={PublisherService.Columns})";
    private const int MaxUniqueNameLength = 65;
    private const int MaxDisplayNameLength = 256;

    private static readonly SolutionVersion InitialVersion = new(1, 0, 0, 0);

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public SolutionService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Lists the visible solutions that match a filter, ordered by unique name.</summary>
    /// <param name="filter">Which solutions to list.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The solutions; empty when none match.</returns>
    /// <exception cref="DataverseException">The filter names a publisher that does not exist, or a request failed.</exception>
    public async Task<IReadOnlyList<Solution>> ListAsync(SolutionFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var conditions = new List<string> { "isvisible eq true" };
        if (!filter.IncludeManaged)
        {
            conditions.Add("ismanaged eq false");
        }

        if (!string.IsNullOrEmpty(filter.Name))
        {
            var text = ODataLiteral.SearchText(filter.Name);
            conditions.Add($"(contains(uniquename,{text}) or contains(friendlyname,{text}))");
        }

        if (!string.IsNullOrEmpty(filter.Publisher))
        {
            conditions.Add($"publisherid/uniquename eq {ODataLiteral.String(filter.Publisher)}");
        }

        var path = $"solutions?{Query}&$filter={string.Join(" and ", conditions)}&$orderby=uniquename";
        var records = await _client.GetCollectionAsync<SolutionRecord>(path, cancellationToken).ConfigureAwait(false);

        // An empty result alone does not tell a mistyped publisher from one without matching solutions.
        if (records.Count == 0 && !string.IsNullOrEmpty(filter.Publisher)
            && await new PublisherService(_client).FindAsync(filter.Publisher, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new DataverseException($"Publisher '{filter.Publisher}' does not exist in {_client.Connection.Environment}.");
        }

        return [.. records.Select(r => r.ToSolution())];
    }

    /// <summary>Finds a solution by unique name.</summary>
    /// <param name="uniqueName">The unique name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The solution, or <see langword="null"/> when none has that unique name.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<Solution?> FindAsync(string uniqueName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueName);
        var path = $"solutions?{Query}&$filter=uniquename eq {ODataLiteral.String(uniqueName)}";
        var records = await _client.GetCollectionAsync<SolutionRecord>(path, cancellationToken).ConfigureAwait(false);
        return records.Count == 0 ? null : records[0].ToSolution();
    }

    /// <summary>Gets a solution by unique name.</summary>
    /// <param name="uniqueName">The unique name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The solution.</returns>
    /// <exception cref="DataverseException">No solution has that unique name, or the request failed.</exception>
    public async Task<Solution> GetAsync(string uniqueName, CancellationToken cancellationToken) =>
        await FindAsync(uniqueName, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Solution '{uniqueName}' does not exist in {_client.Connection.Environment}.");

    /// <summary>
    /// Creates an unmanaged solution. The unique name is a letter followed by letters, digits and
    /// underscores, at most 65 characters.
    /// </summary>
    /// <param name="solution">The values of the solution.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The created solution.</returns>
    /// <exception cref="InputException">A value breaks the rules; nothing was sent.</exception>
    /// <exception cref="DataverseException">The request failed, for example because the unique name is taken.</exception>
    public async Task<Solution> CreateAsync(NewSolution solution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(solution);
        UniqueNames.Validate(solution.UniqueName, "solution", MaxUniqueNameLength);
        UniqueNames.ValidateDisplayName(solution.DisplayName, "solution", MaxDisplayNameLength);

        var values = new Dictionary<string, object?>
        {
            ["uniquename"] = solution.UniqueName,
            ["friendlyname"] = solution.DisplayName,
            ["version"] = (solution.Version ?? InitialVersion).ToString(),
            ["publisherid@odata.bind"] = $"/publishers({solution.Publisher.Id})",
        };
        if (!string.IsNullOrEmpty(solution.Description))
        {
            values["description"] = solution.Description;
        }

        var created = await _client.CreateAsync<SolutionRecord>($"solutions?$select={Columns}", values, cancellationToken)
            .ConfigureAwait(false);
        return created.ToSolution() with { Publisher = solution.Publisher };
    }

    /// <summary>Sets the version of a solution.</summary>
    /// <param name="uniqueName">The unique name of the solution.</param>
    /// <param name="version">The new version.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The previous and the new version.</returns>
    /// <exception cref="DataverseException">No solution has that unique name, or a request failed, for example because the solution is managed.</exception>
    public async Task<SolutionVersionChange> SetVersionAsync(string uniqueName, SolutionVersion version, CancellationToken cancellationToken)
    {
        var solution = await GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        return await UpdateVersionAsync(solution, version, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Increments one part of a solution's version and resets the parts after it to zero.</summary>
    /// <param name="uniqueName">The unique name of the solution.</param>
    /// <param name="part">The part to increment.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The previous and the new version.</returns>
    /// <exception cref="InputException">The part cannot be incremented further.</exception>
    /// <exception cref="DataverseException">
    /// No solution has that unique name, a request failed (for example because the solution is managed),
    /// or the current version is not one dv can read.
    /// </exception>
    public async Task<SolutionVersionChange> IncrementVersionAsync(string uniqueName, SolutionVersionPart part, CancellationToken cancellationToken)
    {
        var solution = await GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        if (!SolutionVersion.TryParse(solution.Version, out var current))
        {
            throw new DataverseException($"Solution '{solution.UniqueName}' has version '{solution.Version}', which cannot be incremented.");
        }

        return await UpdateVersionAsync(solution, current.Increment(part), cancellationToken).ConfigureAwait(false);
    }

    private async Task<SolutionVersionChange> UpdateVersionAsync(Solution solution, SolutionVersion version, CancellationToken cancellationToken)
    {
        await _client.UpdateAsync($"solutions({solution.Id})", new Dictionary<string, object?> { ["version"] = version.ToString() }, cancellationToken)
            .ConfigureAwait(false);
        return new SolutionVersionChange(solution.UniqueName, solution.Version, version);
    }

    /// <summary>A solution as the Web API returns it.</summary>
    internal sealed class SolutionRecord
    {
        /// <summary>Gets or sets the solution ID.</summary>
        [JsonPropertyName("solutionid")]
        public Guid Id { get; set; }

        /// <summary>Gets or sets the unique name.</summary>
        [JsonPropertyName("uniquename")]
        public string UniqueName { get; set; } = string.Empty;

        /// <summary>Gets or sets the friendly name.</summary>
        [JsonPropertyName("friendlyname")]
        public string? FriendlyName { get; set; }

        /// <summary>Gets or sets the version.</summary>
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        /// <summary>Gets or sets whether the solution is managed.</summary>
        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        /// <summary>Gets or sets the description.</summary>
        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Gets or sets the expanded publisher.</summary>
        [JsonPropertyName("publisherid")]
        public PublisherService.PublisherRecord? Publisher { get; set; }

        /// <summary>Converts the record to the public model.</summary>
        /// <returns>The solution; its publisher is empty when the record has none expanded.</returns>
        internal Solution ToSolution() => new(
            Id,
            UniqueName,
            FriendlyName ?? UniqueName,
            Version ?? string.Empty,
            IsManaged,
            Description,
            (Publisher ?? new PublisherService.PublisherRecord()).ToPublisher());
    }
}
