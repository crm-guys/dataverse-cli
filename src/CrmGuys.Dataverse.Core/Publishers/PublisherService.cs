using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Publishers;

/// <summary>Reads and creates publishers.</summary>
public sealed class PublisherService
{
    /// <summary>The columns read for every publisher.</summary>
    internal const string Columns = "publisherid,uniquename,friendlyname,customizationprefix,customizationoptionvalueprefix,description";

    private const int MaxUniqueNameLength = 256;
    private const int MaxDisplayNameLength = 256;

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public PublisherService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Lists all publishers, ordered by unique name.</summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The publishers.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<IReadOnlyList<Publisher>> ListAsync(CancellationToken cancellationToken)
    {
        var records = await _client.GetCollectionAsync<PublisherRecord>($"publishers?$select={Columns}&$orderby=uniquename", cancellationToken)
            .ConfigureAwait(false);
        return [.. records.Select(r => r.ToPublisher())];
    }

    /// <summary>Finds a publisher by unique name.</summary>
    /// <param name="uniqueName">The unique name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The publisher, or <see langword="null"/> when none has that unique name.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<Publisher?> FindAsync(string uniqueName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueName);
        var path = $"publishers?$select={Columns}&$filter=uniquename eq {ODataLiteral.String(uniqueName)}";
        var records = await _client.GetCollectionAsync<PublisherRecord>(path, cancellationToken).ConfigureAwait(false);
        return records.Count == 0 ? null : records[0].ToPublisher();
    }

    /// <summary>
    /// Creates a publisher. The unique name is a letter followed by letters, digits and underscores;
    /// the prefix and option value prefix follow <see cref="PublisherRules"/>.
    /// </summary>
    /// <param name="publisher">The values of the publisher.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The created publisher.</returns>
    /// <exception cref="InputException">A value breaks the rules; nothing was sent.</exception>
    /// <exception cref="DataverseException">The request failed, for example because the unique name or prefix is taken.</exception>
    public async Task<Publisher> CreateAsync(NewPublisher publisher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        UniqueNames.Validate(publisher.UniqueName, "publisher", MaxUniqueNameLength);
        UniqueNames.ValidateDisplayName(publisher.DisplayName, "publisher", MaxDisplayNameLength);
        PublisherRules.ValidatePrefix(publisher.Prefix);
        var optionValuePrefix = publisher.OptionValuePrefix ?? PublisherRules.DefaultOptionValuePrefix(publisher.Prefix);
        PublisherRules.ValidateOptionValuePrefix(optionValuePrefix);

        var values = new Dictionary<string, object?>
        {
            ["uniquename"] = publisher.UniqueName,
            ["friendlyname"] = publisher.DisplayName,
            ["customizationprefix"] = publisher.Prefix,
            ["customizationoptionvalueprefix"] = optionValuePrefix,
        };
        if (!string.IsNullOrEmpty(publisher.Description))
        {
            values["description"] = publisher.Description;
        }

        var created = await _client.CreateAsync<PublisherRecord>($"publishers?$select={Columns}", values, cancellationToken)
            .ConfigureAwait(false);
        return created.ToPublisher();
    }

    /// <summary>A publisher as the Web API returns it.</summary>
    internal sealed class PublisherRecord
    {
        /// <summary>Gets or sets the publisher ID.</summary>
        [JsonPropertyName("publisherid")]
        public Guid Id { get; set; }

        /// <summary>Gets or sets the unique name.</summary>
        [JsonPropertyName("uniquename")]
        public string UniqueName { get; set; } = string.Empty;

        /// <summary>Gets or sets the friendly name.</summary>
        [JsonPropertyName("friendlyname")]
        public string? FriendlyName { get; set; }

        /// <summary>Gets or sets the customization prefix.</summary>
        [JsonPropertyName("customizationprefix")]
        public string? Prefix { get; set; }

        /// <summary>Gets or sets the option value prefix.</summary>
        [JsonPropertyName("customizationoptionvalueprefix")]
        public int? OptionValuePrefix { get; set; }

        /// <summary>Gets or sets the description.</summary>
        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Converts the record to the public model.</summary>
        /// <returns>The publisher.</returns>
        internal Publisher ToPublisher() =>
            new(Id, UniqueName, FriendlyName ?? UniqueName, Prefix ?? string.Empty, OptionValuePrefix ?? 0, Description);
    }
}
