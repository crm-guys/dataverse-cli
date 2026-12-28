using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>
/// Deploys files as web resources: uploads what changed, links language files to the scripts that
/// use them, adds everything to a solution and publishes the changes. Everything is checked before
/// the first write.
/// </summary>
public sealed class WebResourceDeployService
{
    private const string Columns = "webresourceid,name,displayname,content,languagecode,dependencyxml,ismanaged";

    // keeps the URL of a query well below Dataverse's limit
    private const int FilterValues = 25;

    private readonly DataverseClient _client;
    private readonly PublishService _publisher;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="notice">Receives messages for people.</param>
    public WebResourceDeployService(DataverseClient client, Action<string> notice)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(notice);
        _client = client;
        Notice = notice;
        _publisher = new PublishService(client) { Notice = notice };
    }

    private Action<string> Notice { get; }

    /// <summary>Works out what a deployment would change, without changing anything.</summary>
    /// <param name="source">The files.</param>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="options">What the deployment does.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The changes.</returns>
    /// <exception cref="InputException">A file cannot be read, a name is not valid, or the solution is managed.</exception>
    /// <exception cref="UnpublishedChangesException">The deployment would replace unpublished changes.</exception>
    /// <exception cref="SchemaConflictException">The dependencies of a web resource cannot be read.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public async Task<WebResourceDeployment> PreviewAsync(
        WebResourceSource source, string solution, WebResourceDeployOptions options, CancellationToken cancellationToken)
    {
        var (files, target) = await LoadAsync(source, solution, cancellationToken).ConfigureAwait(false);
        return Result(target, await PlanAsync(files, target, options, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Deploys the files.</summary>
    /// <param name="source">The files.</param>
    /// <param name="solution">The unique name of the unmanaged solution the web resources are added to.</param>
    /// <param name="options">What the deployment does.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The changes made.</returns>
    /// <exception cref="InputException">A file cannot be read, a name is not valid, or the solution is managed. Nothing was changed.</exception>
    /// <exception cref="UnpublishedChangesException">The deployment would replace unpublished changes. Nothing was changed.</exception>
    /// <exception cref="SchemaConflictException">The dependencies of a web resource cannot be read. Nothing was changed.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public async Task<WebResourceDeployment> DeployAsync(
        WebResourceSource source, string solution, WebResourceDeployOptions options, CancellationToken cancellationToken)
    {
        var (files, target) = await LoadAsync(source, solution, cancellationToken).ConfigureAwait(false);
        var plan = await PlanAsync(files, target, options, cancellationToken).ConfigureAwait(false);
        if (plan.Managed.Count > 0)
        {
            Notice($"These web resources belong to a managed solution; the deployment changes them on top of it: {string.Join(", ", plan.Managed)}.");
        }

        var sets = plan.ChangeSets();
        if (sets.Count > 1)
        {
            Notice($"The deployment is too large for one transaction. It runs in {sets.Count} transactions; if one fails, the earlier ones stay, "
                + "but nothing is published. Run the command again to complete it.");
        }

        foreach (var set in sets)
        {
            try
            {
                await _client.ExecuteChangeSetAsync(set, cancellationToken).ConfigureAwait(false);
            }
            catch (DataverseException ex) when (ex.StatusCode is null || (int)ex.StatusCode >= 500)
            {
                if (sets.Count > 1 || !await IsWrittenAsync(files, target, options, cancellationToken).ConfigureAwait(false))
                {
                    throw new DataverseException(
                        $"{ex.Message} The environment does not show the changes of the deployment, but Dataverse may still be working on them. "
                        + "Check with --dry-run, or run the command again.",
                        ex);
                }

                Notice($"The answer of Dataverse got lost ({ex.Message}), but the environment shows that all changes were made.");
            }
        }

        await PublishAsync(plan.ToPublish, cancellationToken).ConfigureAwait(false);
        return Result(target, plan);
    }

    private static WebResourceDeployment Result(Solution solution, WebResourcePlan plan) =>
        new(solution.UniqueName, plan.Changes, plan.Kept, plan.Unchanged);

    private async Task PublishAsync(IReadOnlyList<WebResourceChange> changes, CancellationToken cancellationToken)
    {
        if (changes.Count == 0)
        {
            return;
        }

        try
        {
            await _publisher.PublishWebResourcesAsync(changes.Select(c => c.Id), cancellationToken).ConfigureAwait(false);
        }
        catch (DataverseException ex)
        {
            var command = string.Join(" ", changes.Select(c => $"--web-resource \"{c.Name}\""));
            var message = $"The web resources are uploaded, but publishing them failed: {ex.Message} Publish them with: dv publish {command}";
            throw ex.StatusCode is { } status ? new DataverseException(status, ex.ErrorCode, message) : new DataverseException(message, ex);
        }
    }

    private async Task<bool> IsWrittenAsync(
        IReadOnlyList<LoadedWebResource> files, Solution solution, WebResourceDeployOptions options, CancellationToken cancellationToken)
    {
        try
        {
            return (await PlanAsync(files, solution, options, cancellationToken).ConfigureAwait(false)).ChangeSets().Count == 0;
        }
        catch (Exception ex) when (ex is DataverseException or UnpublishedChangesException)
        {
            return false;
        }
    }

    private async Task<(IReadOnlyList<LoadedWebResource> Files, Solution Solution)> LoadAsync(
        WebResourceSource source, string uniqueName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var files = new List<LoadedWebResource>();
        foreach (var file in source.Files)
        {
            try
            {
                files.Add(new LoadedWebResource(file, Convert.ToBase64String(await File.ReadAllBytesAsync(file.Path, cancellationToken).ConfigureAwait(false))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InputException($"Cannot read '{file.Path}': {ex.Message}", ex);
            }
        }

        var solution = await new SolutionService(_client).GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        return solution.IsManaged
            ? throw new InputException($"Solution '{solution.UniqueName}' is managed; web resources are deployed to an unmanaged solution.")
            : (files, solution);
    }

    private async Task<WebResourcePlan> PlanAsync(
        IReadOnlyList<LoadedWebResource> files, Solution solution, WebResourceDeployOptions options, CancellationToken cancellationToken)
    {
        var published = new Dictionary<string, WebResourceVersion>(StringComparer.OrdinalIgnoreCase);
        var drafts = new Dictionary<string, WebResourceVersion>(StringComparer.OrdinalIgnoreCase);
        foreach (var names in files.Select(f => f.File.Name).Chunk(FilterValues))
        {
            var query = $"?$select={Columns}&$filter={string.Join(" or ", names.Select(name => $"name eq {ODataLiteral.String(name)}"))}";
            await ReadAsync("webresourceset" + query, published, cancellationToken).ConfigureAwait(false);
            await ReadAsync("webresourceset/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()" + query, drafts, cancellationToken).ConfigureAwait(false);
        }

        var members = await ReadMembersAsync(solution, drafts.Values, cancellationToken).ConfigureAwait(false);
        var plan = WebResourcePlan.Create(files, new WebResourceState(solution, published, drafts, members), options);
        if (plan.InvalidNames.Count > 0)
        {
            throw new InputException(
                "Dataverse allows only the letters A to Z, digits, '.', '_', '-' and single slashes in the name of a web resource. "
                + $"These names are not valid: {string.Join(", ", plan.InvalidNames.Select(name => $"'{name}'"))}.");
        }

        return plan.Conflicts.Count == 0 ? plan : throw new UnpublishedChangesException("webresource", plan.Conflicts);
    }

    private async Task ReadAsync(string path, Dictionary<string, WebResourceVersion> versions, CancellationToken cancellationToken)
    {
        foreach (var record in await _client.GetCollectionAsync<WebResourceRecord>(path, cancellationToken).ConfigureAwait(false))
        {
            versions[record.Name] = new WebResourceVersion(
                record.Id, record.Name, record.DisplayName, record.Content ?? string.Empty, record.Language, record.Dependencies, record.IsManaged);
        }
    }

    private async Task<Dictionary<Guid, (string Name, bool IsManaged)>> ReadMembersAsync(
        Solution solution, IEnumerable<WebResourceVersion> known, CancellationToken cancellationToken)
    {
        var components = await _client.GetCollectionAsync<ComponentRecord>(
            $"solutioncomponents?$select=objectid&$filter=_solutionid_value eq {solution.Id} and componenttype eq {SolutionComponents.WebResource}",
            cancellationToken).ConfigureAwait(false);
        var ids = components.Select(c => c.ObjectId).OfType<Guid>().ToHashSet();
        var members = known.Where(v => ids.Contains(v.Id)).ToDictionary(v => v.Id, v => (v.Name, v.IsManaged));
        foreach (var chunk in ids.Where(id => !members.ContainsKey(id)).ToList().Chunk(FilterValues))
        {
            var filter = string.Join(" or ", chunk.Select(id => $"webresourceid eq {id}"));
            var records = await _client.GetCollectionAsync<WebResourceRecord>(
                $"webresourceset?$select=webresourceid,name,ismanaged&$filter={filter}", cancellationToken).ConfigureAwait(false);
            foreach (var record in records)
            {
                members[record.Id] = (record.Name, record.IsManaged);
            }
        }

        return members;
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("objectid")]
        public Guid? ObjectId { get; set; }
    }

    private sealed class WebResourceRecord
    {
        [JsonPropertyName("webresourceid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("displayname")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("languagecode")]
        public int? Language { get; set; }

        [JsonPropertyName("dependencyxml")]
        public string? Dependencies { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }
    }
}
