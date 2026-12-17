using System.Globalization;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>Adds existing components to a solution.</summary>
internal static class SolutionComponents
{
    /// <summary>The component type of a table.</summary>
    internal const int Entity = 1;

    /// <summary>The component type of a column.</summary>
    internal const int Attribute = 2;

    /// <summary>The component type of a global choice.</summary>
    internal const int OptionSet = 9;

    /// <summary>The component type of a relationship.</summary>
    internal const int Relationship = 10;

    /// <summary>The component type of a system view.</summary>
    internal const int SavedQuery = 26;

    /// <summary>The component type of a form.</summary>
    internal const int SystemForm = 60;

    /// <summary>The component type of a web resource.</summary>
    internal const int WebResource = 61;

    /// <summary>
    /// Adds a component to the context's solution unless it is in it already, on its own or as a
    /// subcomponent of its table when the solution holds the table with all its subcomponents.
    /// Only the component itself is added, without subcomponents or the components it requires.
    /// </summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="context">The context naming the solution.</param>
    /// <param name="objectId">The metadata ID of the component.</param>
    /// <param name="componentType">The component type, such as <see cref="Entity"/>.</param>
    /// <param name="tableId">The metadata ID of the table a column or relationship belongs to, or <see langword="null"/> for a table or global choice.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns><see langword="true"/> when the component was added; <see langword="false"/> when it was in the solution already.</returns>
    /// <exception cref="DataverseException">A request failed.</exception>
    internal static async Task<bool> EnsureAsync(
        DataverseClient client,
        SchemaContext context,
        Guid objectId,
        int componentType,
        Guid? tableId,
        CancellationToken cancellationToken)
    {
        if (await ContainsAsync(client, context.Solution, objectId, componentType, tableId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await AddAsync(client, context.Solution, objectId, componentType, ComponentAdd.WithoutSubcomponents, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Checks whether a solution holds a component, on its own or as a subcomponent of its table
    /// when the solution holds the table with all its subcomponents.
    /// </summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="solution">The solution.</param>
    /// <param name="objectId">The ID of the component.</param>
    /// <param name="componentType">The component type, such as <see cref="Entity"/>.</param>
    /// <param name="tableId">The metadata ID of the table the component belongs to, or <see langword="null"/> for a component without a table.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns><see langword="true"/> when the solution holds the component.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    internal static async Task<bool> ContainsAsync(
        DataverseClient client,
        Solution solution,
        Guid objectId,
        int componentType,
        Guid? tableId,
        CancellationToken cancellationToken)
    {
        var own = string.Create(CultureInfo.InvariantCulture, $"objectid eq {objectId} and componenttype eq {componentType}");
        // rootcomponentbehavior 0: the solution holds the table with all its subcomponents
        var match = tableId is { } table
            ? string.Create(CultureInfo.InvariantCulture, $"(({own}) or (objectid eq {table} and componenttype eq {Entity} and rootcomponentbehavior eq 0))")
            : own;
        var filter = $"_solutionid_value eq {solution.Id} and {match}";
        var existing = await client.GetCollectionAsync<ComponentRecord>($"solutioncomponents?$select=solutioncomponentid&$filter={filter}", cancellationToken)
            .ConfigureAwait(false);
        return existing.Count > 0;
    }

    /// <summary>Adds a component to a solution with <c>AddSolutionComponent</c>.</summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="solution">The solution.</param>
    /// <param name="objectId">The ID of the component.</param>
    /// <param name="componentType">The component type, such as <see cref="Entity"/>.</param>
    /// <param name="add">What comes along with the component.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the component is added.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    internal static async Task AddAsync(
        DataverseClient client,
        Solution solution,
        Guid objectId,
        int componentType,
        ComponentAdd add,
        CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, object?>
        {
            ["ComponentId"] = objectId,
            ["ComponentType"] = componentType,
            ["SolutionUniqueName"] = solution.UniqueName,
            ["AddRequiredComponents"] = add.RequiredComponents,
            ["DoNotIncludeSubcomponents"] = !add.Subcomponents,
        };
        if (!add.Metadata)
        {
            // an empty list leaves out the table's metadata; null would include it
            parameters["IncludedComponentSettingsValues"] = Array.Empty<string>();
        }

        await client.InvokeAsync<System.Text.Json.JsonElement>("AddSolutionComponent", parameters, longRunning: false, cancellationToken).ConfigureAwait(false);
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("solutioncomponentid")]
        public Guid Id { get; set; }
    }
}

/// <summary>What <c>AddSolutionComponent</c> adds along with a component.</summary>
/// <param name="RequiredComponents">Whether the components it requires are added too.</param>
/// <param name="Subcomponents">Whether a table comes with all its columns, forms, views and other parts.</param>
/// <param name="Metadata">Whether a table comes with its own properties; without them it is a shell.</param>
internal readonly record struct ComponentAdd(bool RequiredComponents, bool Subcomponents, bool Metadata)
{
    /// <summary>Gets the component alone, a table with its properties but none of its parts.</summary>
    internal static ComponentAdd WithoutSubcomponents => new(RequiredComponents: false, Subcomponents: false, Metadata: true);
}
