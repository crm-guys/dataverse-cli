using System.Globalization;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>
/// Adds components that exist already to an unmanaged solution, without changing them. A form,
/// view or column brings its table as a shell: the table without its columns, forms, views or
/// properties, so that a solution export holds only the components that were added.
/// </summary>
public sealed class SolutionComponentService
{
    // a dashboard is a form without a table
    private const string NoTable = "none";

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public SolutionComponentService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Adds a table to a solution as a shell, without its columns, forms, views or properties.</summary>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="logicalName">The logical name of the table.</param>
    /// <param name="requiredComponents">Whether the components the table requires are added too.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The table and whether it was added.</returns>
    /// <exception cref="InputException">The solution is managed.</exception>
    /// <exception cref="DataverseException">The solution or table does not exist, or a request failed.</exception>
    public async Task<ComponentAddition> AddTableAsync(string solution, string logicalName, bool requiredComponents, CancellationToken cancellationToken)
    {
        var target = await UnmanagedAsync(solution, cancellationToken).ConfigureAwait(false);
        var table = await new TableService(_client).GetAsync(logicalName, cancellationToken).ConfigureAwait(false);
        var component = new SolutionComponent(ComponentKind.Table, table.MetadataId, table.LogicalName, null);
        if (await SolutionComponents.ContainsAsync(_client, target, table.MetadataId, SolutionComponents.Entity, null, cancellationToken).ConfigureAwait(false))
        {
            return new ComponentAddition(component, AddedToSolution: false, TableAddedToSolution: false, target.UniqueName);
        }

        await AddShellAsync(target, table, requiredComponents, cancellationToken).ConfigureAwait(false);
        return new ComponentAddition(component, AddedToSolution: true, TableAddedToSolution: false, target.UniqueName);
    }

    /// <summary>Adds a form to a solution, and its table as a shell when the solution does not hold the table yet.</summary>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="formId">The ID of the form.</param>
    /// <param name="requiredComponents">Whether the components the form requires are added too.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The form and whether it and its table were added.</returns>
    /// <exception cref="InputException">The solution is managed.</exception>
    /// <exception cref="DataverseException">The solution or form does not exist, or a request failed.</exception>
    public async Task<ComponentAddition> AddFormAsync(string solution, Guid formId, bool requiredComponents, CancellationToken cancellationToken)
    {
        var target = await UnmanagedAsync(solution, cancellationToken).ConfigureAwait(false);
        var forms = await _client.GetCollectionAsync<FormRecord>(
            string.Create(CultureInfo.InvariantCulture, $"systemforms?$select=formid,name,objecttypecode&$filter=formid eq {formId}"),
            cancellationToken).ConfigureAwait(false);
        var form = forms.Count > 0 ? forms[0] : throw new DataverseException($"Form '{formId}' does not exist in {_client.Connection.Environment}.");
        var table = form.Table is null or NoTable ? null : await new TableService(_client).GetAsync(form.Table, cancellationToken).ConfigureAwait(false);
        return await AddComponentAsync(target, ComponentKind.Form, SolutionComponents.SystemForm, form.Id, form.Name, table, requiredComponents, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Adds a system view to a solution, and its table as a shell when the solution does not hold the table yet.</summary>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="viewId">The ID of the view.</param>
    /// <param name="requiredComponents">Whether the components the view requires are added too.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The view and whether it and its table were added.</returns>
    /// <exception cref="InputException">The solution is managed.</exception>
    /// <exception cref="DataverseException">The solution or view does not exist, or a request failed.</exception>
    public async Task<ComponentAddition> AddViewAsync(string solution, Guid viewId, bool requiredComponents, CancellationToken cancellationToken)
    {
        var target = await UnmanagedAsync(solution, cancellationToken).ConfigureAwait(false);
        var views = await _client.GetCollectionAsync<ViewRecord>(
            string.Create(CultureInfo.InvariantCulture, $"savedqueries?$select=savedqueryid,name,returnedtypecode&$filter=savedqueryid eq {viewId}"),
            cancellationToken).ConfigureAwait(false);
        var view = views.Count > 0 ? views[0] : throw new DataverseException($"View '{viewId}' does not exist in {_client.Connection.Environment}.");
        var table = view.Table is null ? null : await new TableService(_client).GetAsync(view.Table, cancellationToken).ConfigureAwait(false);
        return await AddComponentAsync(target, ComponentKind.View, SolutionComponents.SavedQuery, view.Id, view.Name, table, requiredComponents, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Adds a column to a solution, and its table as a shell when the solution does not hold the
    /// table yet. A custom lookup column brings its relationship, which Dataverse adds on its own.
    /// </summary>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="table">The logical name of the table the column belongs to.</param>
    /// <param name="column">The logical name of the column.</param>
    /// <param name="requiredComponents">Whether the components the column requires are added too.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The column and whether it and its table were added.</returns>
    /// <exception cref="InputException">The solution is managed.</exception>
    /// <exception cref="DataverseException">The solution, table or column does not exist, or a request failed.</exception>
    public async Task<ComponentAddition> AddColumnAsync(string solution, string table, string column, bool requiredComponents, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        var target = await UnmanagedAsync(solution, cancellationToken).ConfigureAwait(false);
        var owner = await new TableService(_client).GetAsync(table, cancellationToken).ConfigureAwait(false);
        var columns = await _client.GetCollectionAsync<ColumnRecord>(
            $"EntityDefinitions({owner.MetadataId})/Attributes?$select=LogicalName,MetadataId&$filter=LogicalName eq {ODataLiteral.String(column.ToLowerInvariant())}",
            cancellationToken).ConfigureAwait(false);
        var found = columns.Count > 0
            ? columns[0]
            : throw new DataverseException($"Table '{owner.LogicalName}' has no column '{column}' in {_client.Connection.Environment}.");
        return await AddComponentAsync(
            target, ComponentKind.Column, SolutionComponents.Attribute, found.MetadataId, found.LogicalName, owner, requiredComponents, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Adds a column that was read already to an unmanaged solution, and its table as a shell when the solution does not hold it yet.</summary>
    /// <param name="solution">The unmanaged solution.</param>
    /// <param name="table">The table the column belongs to.</param>
    /// <param name="columnId">The metadata ID of the column.</param>
    /// <param name="column">The logical name of the column.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The column and whether it and its table were added.</returns>
    /// <exception cref="DataverseException">A request failed.</exception>
    internal Task<ComponentAddition> AddColumnAsync(Solution solution, Table table, Guid columnId, string column, CancellationToken cancellationToken) =>
        AddComponentAsync(solution, ComponentKind.Column, SolutionComponents.Attribute, columnId, column, table, requiredComponents: false, cancellationToken);

    /// <summary>Adds a web resource to a solution.</summary>
    /// <param name="solution">The unique name of the unmanaged solution.</param>
    /// <param name="name">The name of the web resource, such as <c>cts_/scripts/main.js</c>.</param>
    /// <param name="requiredComponents">Whether the components the web resource requires are added too.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The web resource and whether it was added.</returns>
    /// <exception cref="InputException">The solution is managed.</exception>
    /// <exception cref="DataverseException">The solution or web resource does not exist, or a request failed.</exception>
    public async Task<ComponentAddition> AddWebResourceAsync(string solution, string name, bool requiredComponents, CancellationToken cancellationToken)
    {
        var target = await UnmanagedAsync(solution, cancellationToken).ConfigureAwait(false);
        var webResource = await new WebResourceService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false);
        return await AddComponentAsync(
            target, ComponentKind.WebResource, SolutionComponents.WebResource, webResource.Id, webResource.Name, null, requiredComponents, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Solution> UnmanagedAsync(string uniqueName, CancellationToken cancellationToken)
    {
        var solution = await new SolutionService(_client).GetAsync(uniqueName, cancellationToken).ConfigureAwait(false);
        return solution.IsManaged
            ? throw new InputException($"Solution '{solution.UniqueName}' is managed; components can only be added to an unmanaged solution.")
            : solution;
    }

    private async Task<ComponentAddition> AddComponentAsync(
        Solution solution,
        ComponentKind kind,
        int componentType,
        Guid id,
        string name,
        Table? table,
        bool requiredComponents,
        CancellationToken cancellationToken)
    {
        var component = new SolutionComponent(kind, id, name, table?.LogicalName);
        if (await SolutionComponents.ContainsAsync(_client, solution, id, componentType, table?.MetadataId, cancellationToken).ConfigureAwait(false))
        {
            return new ComponentAddition(component, AddedToSolution: false, TableAddedToSolution: false, solution.UniqueName);
        }

        var tableAdded = false;
        if (table is not null
            && !await SolutionComponents.ContainsAsync(_client, solution, table.MetadataId, SolutionComponents.Entity, null, cancellationToken).ConfigureAwait(false))
        {
            await AddShellAsync(solution, table, requiredComponents: false, cancellationToken).ConfigureAwait(false);
            tableAdded = true;
        }

        var add = new ComponentAdd(requiredComponents, Subcomponents: true, Metadata: true);
        await SolutionComponents.AddAsync(_client, solution, id, componentType, add, cancellationToken).ConfigureAwait(false);
        return new ComponentAddition(component, AddedToSolution: true, tableAdded, solution.UniqueName);
    }

    private Task AddShellAsync(Solution solution, Table table, bool requiredComponents, CancellationToken cancellationToken) =>
        SolutionComponents.AddAsync(
            _client,
            solution,
            table.MetadataId,
            SolutionComponents.Entity,
            new ComponentAdd(requiredComponents, Subcomponents: false, Metadata: false),
            cancellationToken);

    private sealed class FormRecord
    {
        [JsonPropertyName("formid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("objecttypecode")]
        public string? Table { get; set; }
    }

    private sealed class ColumnRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }
    }

    private sealed class ViewRecord
    {
        [JsonPropertyName("savedqueryid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("returnedtypecode")]
        public string? Table { get; set; }
    }
}
