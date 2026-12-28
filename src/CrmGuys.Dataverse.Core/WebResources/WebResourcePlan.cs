using System.Text.RegularExpressions;
using System.Xml;
using CrmGuys.Dataverse.Core.Customizations;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>A file with its content, ready to be compared.</summary>
/// <param name="File">The file.</param>
/// <param name="Content">The content in base64, as Dataverse stores it.</param>
internal sealed record LoadedWebResource(WebResourceFile File, string Content);

/// <summary>One version of a web resource in the environment.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Name">The unique name.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Content">The content in base64.</param>
/// <param name="Language">The language code; 0 or <see langword="null"/> for none.</param>
/// <param name="Dependencies">The <c>dependencyxml</c>.</param>
/// <param name="IsManaged">Whether it belongs to a managed solution.</param>
internal sealed record WebResourceVersion(Guid Id, string Name, string? DisplayName, string Content, int? Language, string? Dependencies, bool IsManaged);

/// <summary>What the environment holds before a deployment.</summary>
/// <param name="Solution">The solution.</param>
/// <param name="Published">The published versions of the files' web resources, by name.</param>
/// <param name="Drafts">Their unpublished versions, by name; the same as the published ones when there is no draft.</param>
/// <param name="Members">The web resources of the solution: ID, name and whether they are managed.</param>
internal sealed record WebResourceState(
    Solution Solution,
    IReadOnlyDictionary<string, WebResourceVersion> Published,
    IReadOnlyDictionary<string, WebResourceVersion> Drafts,
    IReadOnlyDictionary<Guid, (string Name, bool IsManaged)> Members);

/// <summary>Works out the writes that make the environment match the files.</summary>
internal sealed partial class WebResourcePlan
{
    // Dataverse refuses requests above 128 MB
    private const int MaxContent = 64 * 1024 * 1024;

    private readonly WebResourceState _state;
    private readonly List<ChangeSetOperation> _operations = [];
    private readonly List<int> _sizes = [];
    private readonly List<WebResourceChange> _changes = [];
    private readonly List<KeptWebResource> _kept = [];
    private readonly List<Draft> _drafts = [];
    private readonly List<string> _managed = [];
    private readonly List<string> _invalidNames = [];

    private WebResourcePlan(WebResourceState state) => _state = state;

    /// <summary>Gets the changes, in the order they are made.</summary>
    internal IReadOnlyList<WebResourceChange> Changes => _changes;

    /// <summary>Gets the web resources of the solution that stay although they are not among the files.</summary>
    internal IReadOnlyList<KeptWebResource> Kept => _kept;

    /// <summary>Gets the drafts the plan would replace although it must not; it cannot run when there are any.</summary>
    internal IReadOnlyList<Draft> Conflicts => _drafts;

    /// <summary>Gets the names of new web resources that Dataverse refuses; the plan cannot run when there are any.</summary>
    internal IReadOnlyList<string> InvalidNames => _invalidNames;

    /// <summary>Gets the names of the managed web resources the plan changes.</summary>
    internal IReadOnlyList<string> Managed => _managed;

    /// <summary>Gets how many files match their web resource already.</summary>
    internal int Unchanged { get; private set; }

    /// <summary>Gets the web resources to publish once the writes are done.</summary>
    internal IReadOnlyList<WebResourceChange> ToPublish =>
        [.. _changes.Where(c => c.Action is WebResourceAction.Create or WebResourceAction.Update or WebResourceAction.Publish)];

    /// <summary>Works out the writes.</summary>
    /// <param name="files">The files.</param>
    /// <param name="state">What the environment holds.</param>
    /// <param name="options">What the deployment does.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="SchemaConflictException">The dependencies of a web resource cannot be read.</exception>
    internal static WebResourcePlan Create(IReadOnlyList<LoadedWebResource> files, WebResourceState state, WebResourceDeployOptions options)
    {
        var plan = new WebResourcePlan(state);
        var ids = files.ToDictionary(
            f => f.File.Name,
            f => state.Drafts.TryGetValue(f.File.Name, out var existing) ? existing.Id : Guid.NewGuid(),
            StringComparer.OrdinalIgnoreCase);

        // a script can only name language files that exist
        foreach (var file in files.OrderBy(f => f.File.LanguageFiles.Count > 0))
        {
            plan.Add(file, ids, options.OverwriteDraft);
        }

        var deployed = ids.Values.ToHashSet();
        foreach (var (id, (name, isManaged)) in state.Members.Where(m => !deployed.Contains(m.Key)).OrderBy(m => m.Value.Name, StringComparer.Ordinal))
        {
            if (isManaged || !options.Prune)
            {
                plan._kept.Add(new(name, id, isManaged ? KeptWebResourceReason.Managed : KeptWebResourceReason.NotPruned));
            }
            else
            {
                plan._changes.Add(new(WebResourceAction.Delete, name, id, []));
                plan.Write(new(HttpMethod.Delete, $"webresourceset({id})", null, $"delete web resource '{name}'"));
            }
        }

        return plan;
    }

    /// <summary>Splits the writes into change sets that Dataverse accepts.</summary>
    /// <returns>The change sets, in order; empty when nothing is written.</returns>
    internal IReadOnlyList<IReadOnlyList<ChangeSetOperation>> ChangeSets()
    {
        var sets = new List<IReadOnlyList<ChangeSetOperation>>();
        var current = new List<ChangeSetOperation>();
        var size = 0;
        foreach (var (operation, length) in _operations.Zip(_sizes))
        {
            if (current.Count == ChangeSet.MaxOperations || (current.Count > 0 && size + length > MaxContent))
            {
                sets.Add(current);
                current = [];
                size = 0;
            }

            current.Add(operation);
            size += length;
        }

        if (current.Count > 0)
        {
            sets.Add(current);
        }

        return sets;
    }

    private static string? AddDependencies(string? xml, WebResourceFile file, Dictionary<string, Guid> ids)
    {
        try
        {
            return WebResourceDependencies.Add(xml, file.LanguageFiles.Select(name => (name, ids[name])));
        }
        catch (XmlException ex)
        {
            throw new SchemaConflictException($"The dependencies of web resource '{file.Name}' cannot be read: {ex.Message}", ex);
        }
    }

    private void Add(LoadedWebResource local, Dictionary<string, Guid> ids, bool overwriteDraft)
    {
        var file = local.File;
        if (!_state.Drafts.TryGetValue(file.Name, out var draft))
        {
            Create(local, ids);
            return;
        }

        var published = _state.Published.GetValueOrDefault(file.Name);
        if (!overwriteDraft && draft.Content != local.Content && draft.Content != published?.Content)
        {
            _drafts.Add(new Draft(DraftKind.WebResource, draft.Id, draft.Name, null, ["content"]));
        }

        var values = new Dictionary<string, object?>();
        if (draft.Content != local.Content)
        {
            values["content"] = local.Content;
        }

        if (file.DisplayName is { } displayName && displayName != draft.DisplayName)
        {
            values["displayname"] = displayName;
        }

        if (file.Language is { } language && language != draft.Language)
        {
            values["languagecode"] = language;
        }

        if (AddDependencies(draft.Dependencies, file, ids) is { } dependencies)
        {
            values["dependencyxml"] = dependencies;
        }

        var before = _changes.Count;
        if (values.Count > 0)
        {
            _changes.Add(new(WebResourceAction.Update, draft.Name, draft.Id, [.. values.Keys]));
            Write(new(HttpMethod.Patch, $"webresourceset({draft.Id})", values, $"update web resource '{draft.Name}'"), local.Content.Length);
            if (draft.IsManaged)
            {
                _managed.Add(draft.Name);
            }
        }
        else if (draft != published)
        {
            _changes.Add(new(WebResourceAction.Publish, draft.Name, draft.Id, []));
        }

        if (!_state.Members.ContainsKey(draft.Id))
        {
            _changes.Add(new(WebResourceAction.AddToSolution, draft.Name, draft.Id, []));
            AddToSolution(draft.Name, draft.Id);
        }

        Unchanged += _changes.Count == before ? 1 : 0;
    }

    private void Create(LoadedWebResource local, Dictionary<string, Guid> ids)
    {
        var file = local.File;
        if (!ValidName().IsMatch(file.Name))
        {
            _invalidNames.Add(file.Name);
        }

        var id = ids[file.Name];
        var values = new Dictionary<string, object?>
        {
            ["webresourceid"] = id,
            ["name"] = file.Name,
            ["displayname"] = file.DisplayName ?? file.Name,
            ["webresourcetype"] = file.Type,
            ["content"] = local.Content,
        };
        if (file.Language is { } language)
        {
            values["languagecode"] = language;
        }

        if (AddDependencies(null, file, ids) is { } dependencies)
        {
            values["dependencyxml"] = dependencies;
        }

        _changes.Add(new(WebResourceAction.Create, file.Name, id, []));
        Write(
            new(HttpMethod.Post, "webresourceset", values, $"create web resource '{file.Name}'") { Solution = _state.Solution.UniqueName },
            local.Content.Length);
    }

    private void AddToSolution(string name, Guid id)
    {
        var parameters = new Dictionary<string, object?>
        {
            ["ComponentId"] = id,
            ["ComponentType"] = SolutionComponents.WebResource,
            ["SolutionUniqueName"] = _state.Solution.UniqueName,
            ["AddRequiredComponents"] = false,
        };
        Write(new(HttpMethod.Post, "AddSolutionComponent", parameters, $"add web resource '{name}' to solution '{_state.Solution.UniqueName}'"));
    }

    private void Write(ChangeSetOperation operation, int size = 0)
    {
        _operations.Add(operation);
        _sizes.Add(size);
    }

    // Dataverse names only letters, digits, periods and slashes in its error, but accepts '_' and '-' too
    [GeneratedRegex("^(?!.*//)[A-Za-z0-9._/-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidName();
}
