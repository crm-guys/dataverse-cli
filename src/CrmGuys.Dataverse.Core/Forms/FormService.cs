using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Forms;

/// <summary>
/// Adds scripts to main and quick create forms, registers their functions for events, and removes
/// both. A change builds on the unpublished version of the form and is saved as a draft. What is
/// as asked for already stays as it is, so a second run changes nothing.
/// </summary>
public sealed partial class FormService
{
    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public FormService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Gets the callback that receives messages for people.</summary>
    public Action<string>? Notice { get; init; }

    /// <summary>Adds a script to a form.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="form">The name of the form in the language of the signed-in user, or its ID.</param>
    /// <param name="library">The name of the web resource, such as <c>cts_/scripts/account.js</c>.</param>
    /// <param name="first">Whether the script loads before the others instead of after them.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">Several forms have that name, or the web resource is no script.</exception>
    /// <exception cref="SchemaConflictException">The <c>formxml</c> of the form cannot be read.</exception>
    /// <exception cref="DataverseException">The table, form or web resource does not exist, or a request failed.</exception>
    public async Task<FormChange> AddLibraryAsync(
        string table, string form, string library, bool first, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        var loaded = await LoadAsync(table, form, cancellationToken).ConfigureAwait(false);
        var position = loaded.Scripts.PositionOf(library);
        var changes = new List<FormChangeAction>();
        var name = await EnsureLibraryAsync(loaded.Scripts, library, first, changes, cancellationToken).ConfigureAwait(false);
        return await SaveAsync(loaded, name, null, changes, first && position > 0 ? ["position"] : [], preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Registers a function for an event of a form, and adds its script when the form does not have it.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="form">The name of the form in the language of the signed-in user, or its ID.</param>
    /// <param name="library">The name of the web resource that holds the function.</param>
    /// <param name="handler">The event and the function.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">Several forms have that name, the web resource is no script, or the handler is not valid.</exception>
    /// <exception cref="SchemaConflictException">The <c>formxml</c> of the form cannot be read.</exception>
    /// <exception cref="DataverseException">
    /// The table, form or web resource does not exist, the column or tab is not on the form, or a request failed.
    /// </exception>
    public async Task<FormChange> AddHandlerAsync(
        string table, string form, string library, FormHandler handler, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        handler = Check(handler);
        if (!FunctionName().IsMatch(handler.Function))
        {
            throw new InputException($"'{handler.Function}' is no function name: write it without parentheses, such as Contoso.Account.onLoad.");
        }

        var loaded = await LoadAsync(table, form, cancellationToken).ConfigureAwait(false);
        var scripts = loaded.Scripts;
        if (handler.Column is { } column && !scripts.HasColumn(column))
        {
            throw new DataverseException($"Column '{column}' is not on {Describe(loaded.Form)}, so its change event never occurs.");
        }

        if (handler.Tab is { } tab && !scripts.HasTab(tab))
        {
            throw new DataverseException($"There is no tab '{tab}' on {Describe(loaded.Form)}. Its tabs are: {string.Join(", ", scripts.Tabs)}.");
        }

        var changes = new List<FormChangeAction>();
        var name = await EnsureLibraryAsync(scripts, library, first: false, changes, cancellationToken).ConfigureAwait(false);
        var differences = scripts.CompareHandler(name, handler);
        if (differences is null)
        {
            scripts.AddHandler(name, handler);
            changes.Add(FormChangeAction.AddHandler);
        }

        return await SaveAsync(loaded, name, handler, changes, differences ?? [], preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes a script from a form. The web resource stays.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="form">The name of the form in the language of the signed-in user, or its ID.</param>
    /// <param name="library">The name of the web resource.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">Several forms have that name.</exception>
    /// <exception cref="SchemaConflictException">The form still calls functions of the script, or its <c>formxml</c> cannot be read.</exception>
    /// <exception cref="DataverseException">The table or form does not exist, or a request failed.</exception>
    public async Task<FormChange> RemoveLibraryAsync(string table, string form, string library, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        var loaded = await LoadAsync(table, form, cancellationToken).ConfigureAwait(false);
        var removed = loaded.Scripts.RemoveLibrary(library);
        if (removed && loaded.Scripts.HandlersOf(library) is { Count: > 0 } handlers)
        {
            throw new SchemaConflictException(
                $"{Capitalize(Describe(loaded.Form))} still calls functions of '{library}': {string.Join(", ", handlers)}. "
                + "Remove them first with 'dv form remove-handler'.");
        }

        return await SaveAsync(loaded, library, null, removed ? [FormChangeAction.RemoveLibrary] : [], [], preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes a function from an event of a form. Its script stays on the form.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="form">The name of the form in the language of the signed-in user, or its ID.</param>
    /// <param name="library">The name of the web resource that holds the function.</param>
    /// <param name="handler">The event and the function; its settings do not matter.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">Several forms have that name, or the handler is not valid.</exception>
    /// <exception cref="SchemaConflictException">The <c>formxml</c> of the form cannot be read.</exception>
    /// <exception cref="DataverseException">The table or form does not exist, or a request failed.</exception>
    public async Task<FormChange> RemoveHandlerAsync(
        string table, string form, string library, FormHandler handler, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(library);
        handler = Check(handler);
        var loaded = await LoadAsync(table, form, cancellationToken).ConfigureAwait(false);
        var removed = loaded.Scripts.RemoveHandler(library, handler);
        return await SaveAsync(loaded, library, handler, removed ? [FormChangeAction.RemoveHandler] : [], [], preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Names a form in a sentence.</summary>
    /// <param name="form">The form.</param>
    /// <returns>The words, such as <c>main form 'Information' of table 'account'</c>.</returns>
    public static string Describe(Form form)
    {
        ArgumentNullException.ThrowIfNull(form);
        return $"{TypeName(form.Type)} form '{form.Name}' of table '{form.Table}'";
    }

    private static string TypeName(FormType type) => type == FormType.Main ? "main" : "quick create";

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static FormHandler Check(FormHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if ((handler.Event == FormEvent.OnChange) != !string.IsNullOrWhiteSpace(handler.Column))
        {
            throw new InputException("The event onchange needs --column, and no other event takes it.");
        }

        if ((handler.Event == FormEvent.TabStateChange) != !string.IsNullOrWhiteSpace(handler.Tab))
        {
            throw new InputException("The event tabstatechange needs --tab, and no other event takes it.");
        }

        return handler with { Column = handler.Column?.ToLowerInvariant() };
    }

    private async Task<LoadedForm> LoadAsync(string table, string nameOrId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrId);
        var form = await FindAsync(table, nameOrId, cancellationToken).ConfigureAwait(false);
        var published = await _client.GetAsync<FormRecord>($"systemforms({form.Id})?$select=formxml", cancellationToken).ConfigureAwait(false);
        var unpublished = await _client.GetAsync<FormRecord>(
            $"systemforms({form.Id})/Microsoft.Dynamics.CRM.RetrieveUnpublished()?$select=formxml", cancellationToken).ConfigureAwait(false);
        try
        {
            return new LoadedForm(
                form,
                new FormScripts(unpublished.FormXml ?? string.Empty),
                !DraftService.SameFormXml(published.FormXml ?? string.Empty, unpublished.FormXml ?? string.Empty));
        }
        catch (XmlException ex)
        {
            throw new SchemaConflictException($"The formxml of {Describe(form)} cannot be read: {ex.Message}", ex);
        }
    }

    private async Task<Form> FindAsync(string tableName, string nameOrId, CancellationToken cancellationToken)
    {
        // a filter with an unknown table fails with an error that nobody understands
        var table = (await new TableService(_client).GetAsync(tableName, cancellationToken).ConfigureAwait(false)).LogicalName;
        var records = await _client.GetCollectionAsync<FormRecord>(
            "systemforms/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=formid,name,type,formactivationstate,ismanaged"
                + $"&$filter=objecttypecode eq {ODataLiteral.String(table)} and (type eq {(int)FormType.Main} or type eq {(int)FormType.QuickCreate})",
            cancellationToken).ConfigureAwait(false);
        var found = Guid.TryParse(nameOrId, out var id)
            ? records.Where(r => r.Id == id).ToList()
            : records.Where(r => string.Equals(r.Name, nameOrId, StringComparison.OrdinalIgnoreCase)).ToList();

        // a deactivated form often keeps the name of the one that replaced it
        if (found.Any(r => r.IsActive))
        {
            found.RemoveAll(r => !r.IsActive);
        }

        switch (found)
        {
            case [var record]:
                return new Form(record.Id, record.Name, record.Type, table, record.IsManaged);
            case []:
                var names = records.Select(r => $"'{r.Name}' ({TypeName(r.Type)})").Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
                throw new DataverseException(
                    $"Table '{table}' has no main or quick create form '{nameOrId}' in {_client.Connection.Environment}. "
                    + (names.Count == 0 ? "It has none at all." : $"Its forms are: {string.Join(", ", names)}."));
            default:
                throw new InputException(
                    $"Table '{table}' has {found.Count} forms named '{nameOrId}'. Pass the ID of one instead: "
                    + $"{string.Join(", ", found.Select(r => $"{r.Id} ({TypeName(r.Type)})"))}.");
        }
    }

    private async Task<string> EnsureLibraryAsync(
        FormScripts scripts, string library, bool first, List<FormChangeAction> changes, CancellationToken cancellationToken)
    {
        if (scripts.PositionOf(library) is >= 0 and var position)
        {
            return scripts.Libraries[position];
        }

        var records = await _client.GetCollectionAsync<WebResourceRecord>(
            $"webresourceset?$select=name,webresourcetype&$filter=name eq {ODataLiteral.String(library)}", cancellationToken).ConfigureAwait(false);
        if (records.Count == 0)
        {
            throw new DataverseException(
                $"Web resource '{library}' does not exist in {_client.Connection.Environment}. Upload it first with 'dv webresource deploy'.");
        }

        if (records[0].Type != WebResourceTypes.Script)
        {
            throw new InputException($"Web resource '{records[0].Name}' is no script.");
        }

        scripts.AddLibrary(records[0].Name, first);
        changes.Add(FormChangeAction.AddLibrary);
        return records[0].Name;
    }

    private async Task<FormChange> SaveAsync(
        LoadedForm loaded,
        string library,
        FormHandler? handler,
        List<FormChangeAction> changes,
        IReadOnlyList<string> differences,
        bool preview,
        CancellationToken cancellationToken)
    {
        if (changes.Count > 0 && loaded.Form.IsManaged)
        {
            Notice?.Invoke($"{Capitalize(Describe(loaded.Form))} belongs to a managed solution; the change is an unmanaged layer on top of it.");
        }

        if (changes.Count > 0 && !preview)
        {
            var values = new Dictionary<string, object?> { ["formxml"] = loaded.Scripts.ToXml() };
            await _client.UpdateAsync($"systemforms({loaded.Form.Id})", values, cancellationToken).ConfigureAwait(false);
        }

        return new FormChange(loaded.Form, library, handler, changes, differences, loaded.HadDraft);
    }

    [GeneratedRegex(@"^[\p{L}_$][\p{L}\p{Nd}_$]*(\.[\p{L}_$][\p{L}\p{Nd}_$]*)*$", RegexOptions.CultureInvariant)]
    private static partial Regex FunctionName();

    private sealed record LoadedForm(Form Form, FormScripts Scripts, bool HadDraft);

    private sealed class FormRecord
    {
        [JsonPropertyName("formid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public FormType Type { get; set; }

        [JsonPropertyName("formactivationstate")]
        public int? ActivationState { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        [JsonPropertyName("formxml")]
        public string? FormXml { get; set; }

        [JsonIgnore]
        public bool IsActive => ActivationState != 0;
    }

    private sealed class WebResourceRecord
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("webresourcetype")]
        public int Type { get; set; }
    }
}
