using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Apps;
using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Core.SiteMaps;

/// <summary>The site map of a model-driven app, which holds the app's navigation.</summary>
/// <param name="Id">The ID, or <see langword="null"/> while the site map does not exist yet.</param>
/// <param name="UniqueName">The unique name; a site map from the app designer has the one of its app.</param>
/// <param name="Name">The display name.</param>
/// <param name="IsManaged">Whether it belongs to a managed solution.</param>
public sealed record SiteMap(Guid? Id, string UniqueName, string Name, bool IsManaged);

/// <summary>The levels of a site map.</summary>
public enum SiteMapEntryKind
{
    /// <summary>An area, which holds groups. An app with several areas shows a menu to switch between them.</summary>
    Area,

    /// <summary>A group, which holds subareas under a heading.</summary>
    Group,

    /// <summary>A subarea, which opens a page.</summary>
    Subarea,
}

/// <summary>What a subarea can open.</summary>
public enum SiteMapTargetKind
{
    /// <summary>The views of a table.</summary>
    Table,

    /// <summary>The dashboards, starting with a certain one.</summary>
    Dashboard,

    /// <summary>A web resource.</summary>
    WebResource,

    /// <summary>A web address.</summary>
    Url,
}

/// <summary>What a subarea opens.</summary>
/// <param name="Kind">The kind of target.</param>
/// <param name="Value">The logical name of the table, the ID of the dashboard, the name of the web resource, or the address.</param>
public sealed record SiteMapTarget(SiteMapTargetKind Kind, string Value);

/// <summary>An area, group or subarea of a site map.</summary>
/// <param name="Kind">The level.</param>
/// <param name="Id">The ID, which commands name the entry by.</param>
/// <param name="Title">The title, or <see langword="null"/> when it has none; a subarea of a table then shows the plural name of the table.</param>
/// <param name="Titles">The titles by language code; <see langword="null"/> unless all languages were read.</param>
/// <param name="Target">What a subarea opens; <see langword="null"/> for areas and groups.</param>
/// <param name="Entries">The groups of an area or the subareas of a group, in order; <see langword="null"/> for a subarea.</param>
public sealed record SiteMapEntry(
    SiteMapEntryKind Kind,
    string Id,
    string? Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Titles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SiteMapTarget? Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SiteMapEntry>? Entries);

/// <summary>Names an entry of a site map.</summary>
/// <param name="Kind">The level.</param>
/// <param name="Id">The ID.</param>
public sealed record SiteMapEntryName(SiteMapEntryKind Kind, string Id)
{
    /// <summary>Names the entry in a sentence.</summary>
    /// <returns>The words, such as <c>group 'cts_sales'</c>.</returns>
    public override string ToString() => $"{Kind.ToString().ToLowerInvariant()} '{Id}'";
}

/// <summary>A site map with its entries.</summary>
/// <param name="App">The app.</param>
/// <param name="SiteMap">The site map.</param>
/// <param name="HasDraft">Whether it has unpublished changes.</param>
/// <param name="Areas">The areas with their groups and subareas, in order, including unpublished changes.</param>
public sealed record SiteMapContents(App App, SiteMap SiteMap, bool HasDraft, IReadOnlyList<SiteMapEntry> Areas);

/// <summary>An entry to add to a site map.</summary>
/// <param name="Kind">The level.</param>
/// <param name="Id">The ID: letters, digits and underscores, used only once in the site map.</param>
/// <param name="Title">The title. Only a subarea of a table can do without one.</param>
public sealed record NewSiteMapEntry(SiteMapEntryKind Kind, string Id, LabelText? Title)
{
    /// <summary>Gets what a subarea opens.</summary>
    public SiteMapTarget? Target { get; init; }
}

/// <summary>
/// Where an entry goes: to the end of its parent, or next to an entry of the same level. At most
/// one of them is given; without any, an area goes to the end of the site map.
/// </summary>
public sealed record SiteMapPosition
{
    /// <summary>Gets the ID of the parent: the area of a group or the group of a subarea.</summary>
    public string? Into { get; init; }

    /// <summary>Gets the ID of the entry to go before.</summary>
    public string? Before { get; init; }

    /// <summary>Gets the ID of the entry to go after.</summary>
    public string? After { get; init; }
}

/// <summary>What a command did with a site map.</summary>
public enum SiteMapAction
{
    /// <summary>Nothing, because everything was as asked for already.</summary>
    None,

    /// <summary>Created the site map and connected it to the app.</summary>
    Create,

    /// <summary>Connected a site map to the app that has the unique name of the app but belonged to none.</summary>
    Connect,

    /// <summary>Changed entries of the site map, or added a table they open to the app.</summary>
    Change,
}

/// <summary>The result of changing a site map, or of its preview.</summary>
/// <param name="App">The app.</param>
/// <param name="SiteMap">The site map.</param>
/// <param name="Action">What happened.</param>
/// <param name="Entries">The entries that were added, moved, renamed or removed.</param>
/// <param name="AddedTable">The logical name of the table that was added to the app because the subarea opens it, if any.</param>
/// <param name="Differences">What an entry that exists already has otherwise than asked for, such as <c>title</c>; it was left as it is.</param>
/// <param name="HadDraft">Whether the site map had unpublished changes before.</param>
public sealed record SiteMapChange(
    App App,
    SiteMap SiteMap,
    SiteMapAction Action,
    IReadOnlyList<SiteMapEntryName> Entries,
    string? AddedTable,
    IReadOnlyList<string> Differences,
    bool HadDraft);
