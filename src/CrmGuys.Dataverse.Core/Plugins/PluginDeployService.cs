using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>
/// Registers a plugin assembly with the steps and custom APIs its classes declare. Everything is
/// checked before the first write, and all writes run in one transaction.
/// </summary>
public sealed class PluginDeployService
{
    // keeps the URL of a query well below Dataverse's limit
    private const int FilterValues = 25;

    private readonly DataverseClient _client;
    private readonly PluginRegistrationService _registrations;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public PluginDeployService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _registrations = new PluginRegistrationService(client);
    }

    /// <summary>Gets or sets what receives messages for people.</summary>
    public Action<string> Notice { get; set; } = _ => { };

    /// <summary>Works out what a deployment would change, without changing anything.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="mode">What the deployment does.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The changes.</returns>
    /// <exception cref="InputException">A registration is invalid, or names a message, table or user that does not exist.</exception>
    /// <exception cref="SchemaConflictException">The environment holds something the deployment must not or cannot change.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public async Task<PluginDeployment> PreviewAsync(PluginAssembly assembly, string solution, PluginDeployMode mode, CancellationToken cancellationToken)
    {
        var target = await GetSolutionAsync(assembly, solution, cancellationToken).ConfigureAwait(false);
        return Result(assembly, target, mode, await PlanAsync(assembly, target, mode, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Deploys the assembly.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="solution">The unique name of the unmanaged solution the registrations are added to.</param>
    /// <param name="mode">What the deployment does.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The changes made.</returns>
    /// <exception cref="InputException">A registration is invalid, or names a message, table or user that does not exist. Nothing was changed.</exception>
    /// <exception cref="SchemaConflictException">The environment holds something the deployment must not or cannot change. Nothing was changed.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public async Task<PluginDeployment> DeployAsync(PluginAssembly assembly, string solution, PluginDeployMode mode, CancellationToken cancellationToken)
    {
        var target = await GetSolutionAsync(assembly, solution, cancellationToken).ConfigureAwait(false);
        var plan = await PlanAsync(assembly, target, mode, cancellationToken).ConfigureAwait(false);
        var parts = plan.Operations.Chunk(ChangeSet.MaxOperations).ToList();
        if (parts.Count > 1)
        {
            Notice($"The deployment needs {plan.Operations.Count} writes, more than fit into one transaction. "
                + $"It runs in {parts.Count} transactions; if one fails, the earlier ones stay. Run the command again to complete it.");
        }

        foreach (var part in parts)
        {
            try
            {
                await _client.ExecuteChangeSetAsync(part, cancellationToken).ConfigureAwait(false);
            }
            catch (DataverseException ex) when (ex.StatusCode is null || (int)ex.StatusCode >= 500)
            {
                if (parts.Count > 1 || !await IsAppliedAsync(assembly, target, mode, cancellationToken).ConfigureAwait(false))
                {
                    throw new DataverseException(
                        $"{ex.Message} The environment does not show the changes of the deployment, but Dataverse may still be working on them. "
                        + "Check with --dry-run, or run the command again.",
                        ex);
                }

                Notice($"The answer of Dataverse got lost ({ex.Message}), but the environment shows that all changes were made.");
            }
        }

        return Result(assembly, target, mode, plan);
    }

    private static PluginDeployment Result(PluginAssembly assembly, Solution solution, PluginDeployMode mode, PluginPlan plan) =>
        new(assembly.Name, assembly.Version, solution.UniqueName, mode, plan.Changes, plan.Kept);

    private async Task<bool> IsAppliedAsync(PluginAssembly assembly, Solution solution, PluginDeployMode mode, CancellationToken cancellationToken)
    {
        try
        {
            return (await PlanAsync(assembly, solution, mode, cancellationToken).ConfigureAwait(false)).Operations.Count == 0;
        }
        catch (DataverseException)
        {
            return false;
        }
    }

    private async Task<Solution> GetSolutionAsync(PluginAssembly assembly, string uniqueName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        PluginRules.Validate(assembly);
        var solution = await new SolutionService(_client).GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        return solution.IsManaged
            ? throw new InputException($"Solution '{solution.UniqueName}' is managed; plugins are deployed to an unmanaged solution.")
            : solution;
    }

    private async Task<PluginPlan> PlanAsync(PluginAssembly assembly, Solution solution, PluginDeployMode mode, CancellationToken cancellationToken)
    {
        var apis = assembly.Types.Where(t => t.CustomApi is not null).Select(t => $"{solution.Publisher.Prefix}_{t.CustomApi!.UniqueName}").ToList();
        var registered = await _registrations.FindAsync(assembly, apis, cancellationToken).ConfigureAwait(false);
        var components = await _client.GetCollectionAsync<ComponentRecord>(
            $"solutioncomponents?$select=objectid&$filter=_solutionid_value eq {solution.Id}", cancellationToken).ConfigureAwait(false);

        var matches = PluginPlan.Match(assembly, registered);
        var messages = new Dictionary<StepKey, (Guid Message, Guid? Filter)>();
        if (mode != PluginDeployMode.Delete)
        {
            messages = await FindMessagesAsync([.. matches.Where(m => m.Registered is null).Select(m => m.Local)], cancellationToken).ConfigureAwait(false);
            await CheckUsersAsync(
                [
                    .. matches.Where(m => m.Local.RunAsUser != m.Registered?.Step.RunAsUser).Select(m => m.Local.RunAsUser).OfType<Guid>().Distinct(),
                ],
                cancellationToken).ConfigureAwait(false);
        }

        var context = new PluginPlanContext(
            solution,
            components.Select(c => c.ObjectId).OfType<Guid>().ToHashSet(),
            registered is null ? await _registrations.FindCustomApisAsync(apis, cancellationToken).ConfigureAwait(false) : [],
            messages);
        return PluginPlan.Create(assembly, registered, context, mode);
    }

    private async Task<Dictionary<StepKey, (Guid Message, Guid? Filter)>> FindMessagesAsync(IReadOnlyList<PluginStep> steps, CancellationToken cancellationToken)
    {
        var ids = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var names in steps.Select(s => s.Message).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(FilterValues))
        {
            var filter = string.Join(" or ", names.Select(n => $"name eq {ODataLiteral.String(n)}"));
            foreach (var message in await _client.GetCollectionAsync<MessageRecord>($"sdkmessages?$select=name&$filter={filter}", cancellationToken).ConfigureAwait(false))
            {
                ids[message.Name] = message.Id;
            }
        }

        var errors = new List<string>();
        var result = new Dictionary<StepKey, (Guid Message, Guid? Filter)>();
        foreach (var group in steps.GroupBy(s => s.Message, StringComparer.OrdinalIgnoreCase))
        {
            if (!ids.TryGetValue(group.Key, out var message))
            {
                errors.Add($"Message '{group.Key}' does not exist.");
                continue;
            }

            var filters = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var tables in group.Select(s => s.Table).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Chunk(FilterValues))
            {
                var filter = string.Join(" or ", tables.Select(t => $"primaryobjecttypecode eq {ODataLiteral.String(t)}"));
                var records = await _client.GetCollectionAsync<FilterRecord>(
                    $"sdkmessagefilters?$select=primaryobjecttypecode&$filter=_sdkmessageid_value eq {message} and iscustomprocessingstepallowed eq true and ({filter})",
                    cancellationToken).ConfigureAwait(false);
                foreach (var record in records)
                {
                    filters.TryAdd(record.Table, record.Id);
                }
            }

            foreach (var step in group)
            {
                if (step.Table is null)
                {
                    result[StepKey.Of(step)] = (message, null);
                }
                else if (filters.TryGetValue(step.Table, out var filter))
                {
                    result[StepKey.Of(step)] = (message, filter);
                }
                else
                {
                    errors.Add($"Table '{step.Table}' does not exist or does not support steps on message '{group.Key}'.");
                }
            }
        }

        return errors.Count == 0
            ? result
            : throw new InputException($"The assembly declares steps the environment does not support:\n  {string.Join("\n  ", errors.Distinct())}");
    }

    private async Task CheckUsersAsync(IReadOnlyList<Guid> users, CancellationToken cancellationToken)
    {
        var missing = users.ToHashSet();
        foreach (var ids in users.Chunk(FilterValues))
        {
            var filter = string.Join(" or ", ids.Select(id => $"systemuserid eq {id}"));
            var found = await _client.GetCollectionAsync<UserRecord>($"systemusers?$select=systemuserid&$filter={filter}", cancellationToken).ConfigureAwait(false);
            missing.ExceptWith(found.Select(u => u.Id));
        }

        if (missing.Count > 0)
        {
            throw new InputException($"Steps run as users that do not exist in the environment: {string.Join(", ", missing)}.");
        }
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("objectid")]
        public Guid? ObjectId { get; set; }
    }

    private sealed class MessageRecord
    {
        [JsonPropertyName("sdkmessageid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    private sealed class FilterRecord
    {
        [JsonPropertyName("sdkmessagefilterid")]
        public Guid Id { get; set; }

        [JsonPropertyName("primaryobjecttypecode")]
        public string Table { get; set; } = string.Empty;
    }

    private sealed class UserRecord
    {
        [JsonPropertyName("systemuserid")]
        public Guid Id { get; set; }
    }
}
