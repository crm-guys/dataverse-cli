using System.Net;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Choices;

/// <summary>Creates and reads global choices.</summary>
public sealed class ChoiceService
{
    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public ChoiceService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Finds a global choice by name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The choice, or <see langword="null"/> when no global choice has that name.</returns>
    /// <exception cref="SchemaConflictException">The global option set with that name is not a choice, for example a yes/no option set.</exception>
    /// <exception cref="DataverseException">The request failed.</exception>
    public async Task<Choice?> FindAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            var record = await _client.GetAsync<OptionSetRecord>($"GlobalOptionSetDefinitions(Name={ODataLiteral.String(name)})", cancellationToken)
                .ConfigureAwait(false);
            return record.ToChoice();
        }
        catch (DataverseException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>Gets a global choice by name.</summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The choice.</returns>
    /// <exception cref="SchemaConflictException">The global option set with that name is not a choice.</exception>
    /// <exception cref="DataverseException">No global choice has that name, or the request failed.</exception>
    public async Task<Choice> GetAsync(string name, CancellationToken cancellationToken) =>
        await FindAsync(name, cancellationToken).ConfigureAwait(false)
            ?? throw new DataverseException($"Global choice '{name}' does not exist in {_client.Connection.Environment}.");

    /// <summary>
    /// Creates a global choice in the context's solution. When a global choice with the name exists
    /// already, it is left unchanged and only added to the solution if it is not in it.
    /// </summary>
    /// <param name="choice">The values of the choice.</param>
    /// <param name="context">The solution, prefix and languages to use.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The choice and whether it was created.</returns>
    /// <exception cref="InputException">A value breaks the rules; nothing was sent.</exception>
    /// <exception cref="SchemaConflictException">A global option set with the name exists, but is not a choice.</exception>
    /// <exception cref="DataverseException">A request failed.</exception>
    public async Task<SchemaChange<Choice>> CreateAsync(NewChoice choice, SchemaContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(context);
        SchemaNames.Validate(choice.Name, context.Prefix, "choice");
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "Microsoft.Dynamics.CRM.OptionSetMetadata",
            ["Name"] = choice.Name,
            ["DisplayName"] = context.Label(choice.DisplayName, "display name"),
            ["OptionSetType"] = "Picklist",
            ["IsGlobal"] = true,
            ["Options"] = ChoiceOptions.ToMetadata(choice.Options, context),
        };
        if (choice.Description is not null)
        {
            payload["Description"] = context.Label(choice.Description, "description");
        }

        var existing = await FindAsync(choice.Name, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            var added = await SolutionComponents.EnsureAsync(_client, context, existing.MetadataId, SolutionComponents.OptionSet, null, cancellationToken)
                .ConfigureAwait(false);
            return new SchemaChange<Choice>(existing, Created: false, added, context.Solution.UniqueName);
        }

        var id = await _client.CreateForIdAsync("GlobalOptionSetDefinitions", payload, context.SolutionHeader(), longRunning: true, cancellationToken).ConfigureAwait(false);
        var created = await _client.GetAsync<OptionSetRecord>($"GlobalOptionSetDefinitions({id})", cancellationToken).ConfigureAwait(false);
        return new SchemaChange<Choice>(created.ToChoice(), Created: true, AddedToSolution: false, context.Solution.UniqueName);
    }

    private sealed class OptionSetRecord
    {
        [JsonPropertyName("Name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }

        [JsonPropertyName("OptionSetType")]
        public string? OptionSetType { get; set; }

        [JsonPropertyName("Options")]
        public List<OptionRecord>? Options { get; set; }

        public Choice ToChoice() =>
            OptionSetType is "Picklist"
                ? new Choice(Name, MetadataId, [.. (Options ?? []).Select(o => new ChoiceOption(o.Value, o.Label?.Text))])
                : throw new SchemaConflictException($"Global option set '{Name}' exists already, but is of type {OptionSetType}, not a choice.");
    }

    private sealed class OptionRecord
    {
        [JsonPropertyName("Value")]
        public int Value { get; set; }

        [JsonPropertyName("Label")]
        public LabelRecord? Label { get; set; }
    }
}
