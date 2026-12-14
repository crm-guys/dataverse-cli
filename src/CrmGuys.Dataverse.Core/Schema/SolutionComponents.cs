using System.Globalization;
using System.Text.Json.Serialization;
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
        var own = string.Create(CultureInfo.InvariantCulture, $"objectid eq {objectId} and componenttype eq {componentType}");
        // rootcomponentbehavior 0: the solution holds the table with all its subcomponents
        var match = tableId is { } table
            ? string.Create(CultureInfo.InvariantCulture, $"(({own}) or (objectid eq {table} and componenttype eq {Entity} and rootcomponentbehavior eq 0))")
            : own;
        var filter = $"_solutionid_value eq {context.Solution.Id} and {match}";
        var existing = await client.GetCollectionAsync<ComponentRecord>($"solutioncomponents?$select=solutioncomponentid&$filter={filter}", cancellationToken)
            .ConfigureAwait(false);
        if (existing.Count > 0)
        {
            return false;
        }

        var parameters = new Dictionary<string, object?>
        {
            ["ComponentId"] = objectId,
            ["ComponentType"] = componentType,
            ["SolutionUniqueName"] = context.Solution.UniqueName,
            ["AddRequiredComponents"] = false,
            ["DoNotIncludeSubcomponents"] = true,
        };
        await client.InvokeAsync<System.Text.Json.JsonElement>("AddSolutionComponent", parameters, longRunning: false, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("solutioncomponentid")]
        public Guid Id { get; set; }
    }
}
