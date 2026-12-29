using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using CrmGuys.Dataverse.Core.Apps;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.SiteMaps;

/// <summary>
/// Creates the site map of a model-driven app and changes its areas, groups and subareas. A change
/// builds on the unpublished version of the site map and is saved as a draft, which goes live when
/// the app is published. What is as asked for already stays as it is, so a second run changes nothing.
/// </summary>
public sealed partial class SiteMapService
{
    // RetrieveUnpublished does not support site maps, RetrieveUnpublishedMultiple does
    private const string Unpublished =
        "sitemaps/Microsoft.Dynamics.CRM.RetrieveUnpublishedMultiple()?$select=sitemapid,sitemapname,sitemapnameunique,ismanaged,componentstate,sitemapxml&$filter=";

    private readonly DataverseClient _client;
    private readonly AppService _apps;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public SiteMapService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _apps = new AppService(client);
    }

    /// <summary>Gets the callback that receives messages for people.</summary>
    public Action<string>? Notice { get; init; }

    /// <summary>Gets the language of titles given without a language code; the base language of the environment when <see langword="null"/>.</summary>
    public int? Language { get; init; }

    /// <summary>Reads the site map of an app, including unpublished changes.</summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="allLanguages">Whether to read the titles in every language.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The site map with its entries.</returns>
    /// <exception cref="InputException"><see cref="Language"/> is not provisioned.</exception>
    /// <exception cref="SchemaConflictException">The <c>sitemapxml</c> cannot be read.</exception>
    /// <exception cref="DataverseException">The app does not exist or has no site map, or a request failed.</exception>
    public async Task<SiteMapContents> GetAsync(string app, bool allLanguages, CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(app, cancellationToken).ConfigureAwait(false);
        var languages = await LabelLanguages.LoadAsync(_client, Language, cancellationToken).ConfigureAwait(false);
        return new SiteMapContents(
            loaded.Contents.App,
            loaded.SiteMap,
            loaded.HadDraft,
            loaded.Document.Read([languages.DefaultLanguage, languages.BaseLanguage], allLanguages));
    }

    /// <summary>
    /// Creates the site map of an app that has none, with one area, one group and one subarea,
    /// because Dataverse does not save an empty one. A site map that has the unique name of the app
    /// but belongs to no app is connected instead, as the app designer does it.
    /// </summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="area">The area; its title defaults to the name of the app.</param>
    /// <param name="group">The group; its title defaults to the name of the app.</param>
    /// <param name="subarea">The subarea.</param>
    /// <param name="solution">The unique name of the unmanaged solution the site map goes to.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">An entry is not valid, or the solution is managed.</exception>
    /// <exception cref="DataverseException">The app, the solution or what the subarea opens does not exist, or a request failed.</exception>
    public async Task<SiteMapChange> CreateAsync(
        string app,
        NewSiteMapEntry area,
        NewSiteMapEntry group,
        NewSiteMapEntry subarea,
        string solution,
        bool preview,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentNullException.ThrowIfNull(group);
        Check(area);
        Check(group);
        Check(subarea);
        if (new[] { area.Id, group.Id, subarea.Id }.Distinct(StringComparer.OrdinalIgnoreCase).Count() < 3)
        {
            throw new InputException("The area, the group and the subarea need different IDs.");
        }

        var contents = await _apps.LoadContentsAsync(app, cancellationToken).ConfigureAwait(false);
        if (contents.SiteMapId is not null)
        {
            var loaded = await LoadAsync(contents, cancellationToken).ConfigureAwait(false);
            return new SiteMapChange(contents.App, loaded.SiteMap, SiteMapAction.None, [], null, [], loaded.HadDraft);
        }

        NoticeManaged(contents.App.IsManaged, $"App '{contents.App.UniqueName}'");
        var target = await ResolveAsync(subarea.Target!, contents, cancellationToken).ConfigureAwait(false);
        var unconnected = await _client.GetCollectionAsync<SiteMapRecord>(
            $"{Unpublished}sitemapnameunique eq {ODataLiteral.String(contents.App.UniqueName)}", cancellationToken).ConfigureAwait(false);
        if (unconnected.Count > 0)
        {
            var record = unconnected[0];
            await ConnectAsync(contents.App, record.Id, target.Missing, preview, cancellationToken).ConfigureAwait(false);
            return new SiteMapChange(
                contents.App, record.ToSiteMap(), SiteMapAction.Connect, [], target.Missing?.LogicalName, [], record.IsDraft);
        }

        var schema = await SchemaContext.LoadAsync(_client, solution, Language, cancellationToken).ConfigureAwait(false);
        var appName = new Label(new Dictionary<int, string> { [schema.Languages.BaseLanguage] = contents.App.Name });
        var document = new SiteMapDocument("<SiteMap />");
        List<SiteMapEntryName> entries =
        [
            document.Add(area.Kind, area.Id, Resolve(area, schema.Languages) ?? appName, null, new SiteMapPosition()),
            document.Add(group.Kind, group.Id, Resolve(group, schema.Languages) ?? appName, null, new SiteMapPosition { Into = area.Id }),
            document.Add(subarea.Kind, subarea.Id, Resolve(subarea, schema.Languages), target.Target, new SiteMapPosition { Into = group.Id }),
        ];
        Guid? id = null;
        if (!preview)
        {
            var values = new Dictionary<string, object?>
            {
                ["sitemapname"] = contents.App.Name,
                ["sitemapnameunique"] = contents.App.UniqueName,
                ["isappaware"] = true,
                ["sitemapxml"] = document.ToXml(),
            };
            id = await _client.CreateForIdAsync("sitemaps", values, schema.SolutionHeader(), longRunning: true, cancellationToken).ConfigureAwait(false);
            await ConnectAsync(contents.App, id.Value, target.Missing, preview, cancellationToken).ConfigureAwait(false);
        }

        return new SiteMapChange(
            contents.App,
            new SiteMap(id, contents.App.UniqueName, contents.App.Name, IsManaged: false),
            SiteMapAction.Create,
            entries,
            target.Missing?.LogicalName,
            [],
            HadDraft: false);
    }

    /// <summary>Adds an entry to the site map of an app. A table that a new subarea opens is added to the app too.</summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="position">Where it goes.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed. An entry that has the ID already is left as it is, and the result names what differs.</returns>
    /// <exception cref="InputException">The entry or the position is not valid.</exception>
    /// <exception cref="SchemaConflictException">An entry of another level has the ID, or the <c>sitemapxml</c> cannot be read or not in full.</exception>
    /// <exception cref="DataverseException">
    /// The app, the entry the position names or what the subarea opens does not exist, the app has no site map, or a request failed.
    /// </exception>
    public async Task<SiteMapChange> AddAsync(
        string app, NewSiteMapEntry entry, SiteMapPosition position, bool preview, CancellationToken cancellationToken)
    {
        Check(entry);
        Check(position);
        if (entry is { Kind: not SiteMapEntryKind.Subarea, Title: null })
        {
            throw new InputException($"The {new SiteMapEntryName(entry.Kind, entry.Id)} needs a title.");
        }

        var loaded = await LoadAsync(app, cancellationToken).ConfigureAwait(false);
        var document = loaded.Document;
        var title = entry.Title is null
            ? null
            : Resolve(entry, await LabelLanguages.LoadAsync(_client, Language, cancellationToken).ConfigureAwait(false));
        var target = entry.Target is null ? null : await ResolveAsync(entry.Target, loaded.Contents, cancellationToken).ConfigureAwait(false);
        if (document.Find(entry.Id) is { } existing)
        {
            if (existing.Kind != entry.Kind)
            {
                throw new SchemaConflictException($"The ID '{entry.Id}' belongs to {existing} already. Choose another one.");
            }

            var differences = new List<string>();
            if (target is not null && document.TargetOf(entry.Id) != target.Target)
            {
                differences.Add("target");
            }

            if (title is not null && !document.HasTitle(entry.Id, title))
            {
                differences.Add("title");
            }

            if (position.Into is { } parent && !string.Equals(parent, document.ParentOf(entry.Id), StringComparison.OrdinalIgnoreCase))
            {
                differences.Add(entry.Kind == SiteMapEntryKind.Group ? "area" : "group");
            }

            var missingTable = differences.Contains("target") ? null : target?.Missing;
            return await SaveAsync(loaded, [], differences, missingTable, preview, cancellationToken).ConfigureAwait(false);
        }

        if (target is { Target: { Kind: SiteMapTargetKind.Table } table } && document.SubareasOf(table.Value) is { Count: > 0 } same)
        {
            Notice?.Invoke($"The site map opens table '{table.Value}' already, with: {string.Join(", ", same)}.");
        }

        var added = document.Add(entry.Kind, entry.Id, title, target?.Target, position);
        return await SaveAsync(loaded, [added], [], target?.Missing, preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Moves entries of one level, which end up next to each other in the order given.</summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="ids">The IDs of the entries.</param>
    /// <param name="position">Where they go.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">The entries are of different levels, or the position does not suit them.</exception>
    /// <exception cref="SchemaConflictException">Several entries have an ID, or the <c>sitemapxml</c> cannot be read or not in full.</exception>
    /// <exception cref="DataverseException">The app or an entry does not exist, the app has no site map, or a request failed.</exception>
    public async Task<SiteMapChange> MoveAsync(
        string app, IReadOnlyList<string> ids, SiteMapPosition position, bool preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        Check(position);
        if (ids.Count == 0)
        {
            throw new InputException("Name at least one entry to move.");
        }

        if (position is { Into: null, Before: null, After: null })
        {
            throw new InputException("Say where the entries go: into an entry, or before or after one.");
        }

        var loaded = await LoadAsync(app, cancellationToken).ConfigureAwait(false);
        return await SaveAsync(loaded, loaded.Document.Move(ids, position), [], null, preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Changes the title of an entry. Languages the title does not name keep their text.</summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="id">The ID of the entry.</param>
    /// <param name="title">The new title.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="InputException">The title uses a language that is not provisioned.</exception>
    /// <exception cref="SchemaConflictException">Several entries have the ID, or the <c>sitemapxml</c> cannot be read or not in full.</exception>
    /// <exception cref="DataverseException">The app or the entry does not exist, the app has no site map, or a request failed.</exception>
    public async Task<SiteMapChange> SetTitleAsync(string app, string id, LabelText title, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(title);
        var loaded = await LoadAsync(app, cancellationToken).ConfigureAwait(false);
        var languages = await LabelLanguages.LoadAsync(_client, Language, cancellationToken).ConfigureAwait(false);
        var label = languages.ResolveChange(title, "title");
        IReadOnlyList<SiteMapEntryName> changed = loaded.Document.HasTitle(id, label) ? [] : [loaded.Document.SetTitle(id, label)];
        return await SaveAsync(loaded, changed, [], null, preview, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes an entry. Tables, dashboards and web resources that it opens stay in the app.</summary>
    /// <param name="app">The unique name of the app.</param>
    /// <param name="id">The ID of the entry.</param>
    /// <param name="withContents">Whether to remove an area or group that is not empty, with everything in it.</param>
    /// <param name="preview">Whether to only work out the change.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What changed; nothing when the site map has no such entry.</returns>
    /// <exception cref="SchemaConflictException">
    /// The entry is not empty, no subarea would be left, several entries have the ID, or the <c>sitemapxml</c> cannot be read or not in full.
    /// </exception>
    /// <exception cref="DataverseException">The app does not exist or has no site map, or a request failed.</exception>
    public async Task<SiteMapChange> RemoveAsync(string app, string id, bool withContents, bool preview, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var loaded = await LoadAsync(app, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<SiteMapEntryName> removed = loaded.Document.Find(id) is null ? [] : loaded.Document.Remove(id);
        if (removed.Count > 1 && !withContents)
        {
            throw new SchemaConflictException(
                $"The {removed[0]} is not empty; it holds {string.Join(", ", removed.Skip(1))}. Move them first, or pass --with-contents to remove them too.");
        }

        if (removed.Count > 0 && !loaded.Document.HasSubarea)
        {
            throw new SchemaConflictException($"Without {removed[0]} the site map would have no subarea, and Dataverse does not save such a site map. Add another one first.");
        }

        return await SaveAsync(loaded, removed, [], null, preview, cancellationToken).ConfigureAwait(false);
    }

    private static Label? Resolve(NewSiteMapEntry entry, LabelLanguages languages) => entry.Title is { } title ? languages.Resolve(title, "title") : null;

    private static void Check(NewSiteMapEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!EntryId().IsMatch(entry.Id))
        {
            throw new InputException($"'{entry.Id}' is not a valid ID: use letters, digits and underscores.");
        }

        if (entry is { Kind: SiteMapEntryKind.Subarea, Target: null })
        {
            throw new InputException("Name what the subarea opens: a table, a dashboard, a web resource or an address.");
        }

        if (entry is { Target.Kind: not SiteMapTargetKind.Table, Title: null })
        {
            throw new InputException("The subarea needs a title; only one that opens a table can do without.");
        }
    }

    private static void Check(SiteMapPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (new[] { position.Into, position.Before, position.After }.Count(p => p is not null) > 1)
        {
            throw new InputException("Name only one place: into an entry, before one or after one.");
        }
    }

    private void NoticeManaged(bool isManaged, string what)
    {
        if (isManaged)
        {
            Notice?.Invoke($"{what} belongs to a managed solution; the change is an unmanaged layer on top of it.");
        }
    }

    private async Task<ResolvedTarget> ResolveAsync(SiteMapTarget target, AppContents contents, CancellationToken cancellationToken)
    {
        switch (target.Kind)
        {
            case SiteMapTargetKind.Table:
                var table = await new TableService(_client).GetAsync(target.Value, cancellationToken).ConfigureAwait(false);
                return new ResolvedTarget(target with { Value = table.LogicalName }, contents.Held.Contains(table.MetadataId) ? null : table);
            case SiteMapTargetKind.WebResource:
                var resource = await new WebResourceService(_client).GetAsync(target.Value, cancellationToken).ConfigureAwait(false);
                return new ResolvedTarget(target with { Value = resource.Name }, null);
            case SiteMapTargetKind.Dashboard:
                if (!Guid.TryParse(target.Value, out var id))
                {
                    throw new InputException($"'{target.Value}' is not the ID of a dashboard.");
                }

                // a dashboard is a form without a table
                var dashboards = await _client.GetCollectionAsync<DashboardRecord>(
                    $"systemforms?$select=formid&$filter=formid eq {id} and objecttypecode eq 'none'", cancellationToken).ConfigureAwait(false);
                return dashboards.Count > 0
                    ? new ResolvedTarget(target with { Value = id.ToString() }, null)
                    : throw new DataverseException($"Dashboard '{id}' does not exist in {_client.Connection.Environment}.");
            default:
                return Uri.TryCreate(target.Value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                    ? new ResolvedTarget(target, null)
                    : throw new InputException($"'{target.Value}' is not a web address: write it in full, such as https://contoso.com/help.");
        }
    }

    private async Task<LoadedSiteMap> LoadAsync(string app, CancellationToken cancellationToken) =>
        await LoadAsync(await _apps.LoadContentsAsync(app, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    private async Task<LoadedSiteMap> LoadAsync(AppContents contents, CancellationToken cancellationToken)
    {
        if (contents.SiteMapId is not { } id)
        {
            throw new DataverseException($"App '{contents.App.UniqueName}' has no site map. Create one with 'dv app sitemap create'.");
        }

        var records = await _client.GetCollectionAsync<SiteMapRecord>($"{Unpublished}sitemapid eq {id}", cancellationToken).ConfigureAwait(false);
        var record = records.Count > 0
            ? records[0]
            : throw new DataverseException($"Site map '{id}' of app '{contents.App.UniqueName}' does not exist in {_client.Connection.Environment}.");
        var published = await _client.GetAsync<SiteMapRecord>($"sitemaps({id})?$select=sitemapxml", cancellationToken).ConfigureAwait(false);
        try
        {
            // the unpublished version comes without the conditions on visibility and without the
            // entries they hide, so it is read only when there is a draft
            var complete = new SiteMapDocument(published.Xml ?? string.Empty);
            return record.IsDraft
                ? new LoadedSiteMap(contents, record.ToSiteMap(), new SiteMapDocument(record.Xml ?? string.Empty), HadDraft: true, IsIncomplete: complete.HasConditions)
                : new LoadedSiteMap(contents, record.ToSiteMap(), complete, HadDraft: false, IsIncomplete: false);
        }
        catch (XmlException ex)
        {
            throw new SchemaConflictException($"The sitemapxml of app '{contents.App.UniqueName}' cannot be read: {ex.Message}", ex);
        }
    }

    private Task ConnectAsync(App app, Guid siteMapId, Table? table, bool preview, CancellationToken cancellationToken)
    {
        if (preview)
        {
            return Task.CompletedTask;
        }

        List<Dictionary<string, object?>> references = [AppService.Reference("sitemap", "sitemapid", siteMapId)];
        if (table is not null)
        {
            references.Add(AppService.Reference(table.LogicalName, table.PrimaryIdAttribute, table.MetadataId));
        }

        return _apps.AddAsync(app, references, cancellationToken);
    }

    private async Task<SiteMapChange> SaveAsync(
        LoadedSiteMap loaded,
        IReadOnlyList<SiteMapEntryName> changed,
        IReadOnlyList<string> differences,
        Table? missingTable,
        bool preview,
        CancellationToken cancellationToken)
    {
        var app = loaded.Contents.App;
        if (changed.Count > 0)
        {
            if (loaded.IsIncomplete)
            {
                throw new SchemaConflictException(
                    $"The site map of app '{app.UniqueName}' has unpublished changes and entries that show only under a condition. Dataverse does not return such a draft in full, "
                    + $"so changing it would lose these entries. Publish the app first with 'dv publish --app {app.UniqueName}', or use the app designer.");
            }

            NoticeManaged(loaded.SiteMap.IsManaged, $"The site map of app '{app.UniqueName}'");
        }

        // the table goes first, so that a failure leaves no entry that opens nothing
        if (missingTable is not null && !preview)
        {
            await _apps.AddAsync(
                app, [AppService.Reference(missingTable.LogicalName, missingTable.PrimaryIdAttribute, missingTable.MetadataId)], cancellationToken).ConfigureAwait(false);
        }

        if (changed.Count > 0 && !preview)
        {
            var values = new Dictionary<string, object?> { ["sitemapxml"] = loaded.Document.ToXml() };
            await _client.UpdateAsync($"sitemaps({loaded.SiteMap.Id})", values, cancellationToken).ConfigureAwait(false);
        }

        return new SiteMapChange(
            app,
            loaded.SiteMap,
            changed.Count > 0 || missingTable is not null ? SiteMapAction.Change : SiteMapAction.None,
            changed,
            missingTable?.LogicalName,
            differences,
            loaded.HadDraft);
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EntryId();

    private sealed record LoadedSiteMap(AppContents Contents, SiteMap SiteMap, SiteMapDocument Document, bool HadDraft, bool IsIncomplete);

    /// <summary>What a subarea opens, checked against the environment.</summary>
    /// <param name="Target">The target, spelled as in Dataverse.</param>
    /// <param name="Missing">The table to open, when the app does not hold it yet.</param>
    private sealed record ResolvedTarget(SiteMapTarget Target, Table? Missing);

    private sealed class DashboardRecord
    {
        [JsonPropertyName("formid")]
        public Guid Id { get; set; }
    }

    private sealed class SiteMapRecord
    {
        [JsonPropertyName("sitemapid")]
        public Guid Id { get; set; }

        [JsonPropertyName("sitemapname")]
        public string? Name { get; set; }

        [JsonPropertyName("sitemapnameunique")]
        public string? UniqueName { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        [JsonPropertyName("sitemapxml")]
        public string? Xml { get; set; }

        [JsonPropertyName("componentstate")]
        public int State { get; set; }

        [JsonIgnore]
        public bool IsDraft => State == 1;

        internal SiteMap ToSiteMap() => new(Id, UniqueName ?? string.Empty, Name ?? string.Empty, IsManaged);
    }
}
