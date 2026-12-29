using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.SiteMaps;

/// <summary>
/// The <c>sitemapxml</c> of a site map. Changes touch only the entries they are for; everything
/// else stays as it is.
/// </summary>
internal sealed class SiteMapDocument
{
    private const string DashboardPage = "/workplace/home_dashboards.aspx";
    private const string WebResourcePrefix = "$webresource:";
    private const string Condition = "IsVisible";

    private readonly XElement _root;

    /// <summary>Reads a <c>sitemapxml</c>.</summary>
    /// <param name="siteMapXml">The <c>sitemapxml</c>.</param>
    /// <exception cref="XmlException">The value is no XML.</exception>
    internal SiteMapDocument(string siteMapXml) => _root = XElement.Parse(siteMapXml, LoadOptions.PreserveWhitespace);

    /// <summary>Gets whether a subarea is always visible; Dataverse does not save a site map without one.</summary>
    internal bool HasSubarea => Always(Always(Always(_root.Elements("Area")).Elements("Group")).Elements("SubArea")).Any();

    /// <summary>Gets whether the visibility of an entry depends on a condition, as in site maps of Microsoft.</summary>
    internal bool HasConditions => _root.Descendants(Condition).Any();

    /// <summary>Writes the <c>sitemapxml</c>.</summary>
    /// <returns>The <c>sitemapxml</c> with the changes.</returns>
    internal string ToXml() => _root.ToString(SaveOptions.DisableFormatting);

    /// <summary>Reads all entries.</summary>
    /// <param name="languages">The languages of the title to show, the preferred one first.</param>
    /// <param name="allLanguages">Whether to read the titles in every language too.</param>
    /// <returns>The areas with their groups and subareas.</returns>
    internal IReadOnlyList<SiteMapEntry> Read(IReadOnlyList<int> languages, bool allLanguages)
    {
        return [.. _root.Elements("Area").Select(ReadTree)];

        SiteMapEntry ReadTree(XElement element)
        {
            var kind = KindOf(element);
            var titles = Titles(element);
            var language = languages.Concat(titles.Keys).FirstOrDefault(titles.ContainsKey);
            return new SiteMapEntry(
                kind,
                IdOf(element),
                titles.GetValueOrDefault(language) ?? (string?)element.Attribute("Title"),
                allLanguages ? titles : null,
                Target(element),
                kind == SiteMapEntryKind.Subarea ? null : [.. element.Elements(ElementName(kind + 1)).Select(ReadTree)]);
        }
    }

    /// <summary>Finds an entry.</summary>
    /// <param name="id">The ID.</param>
    /// <returns>The entry, or <see langword="null"/> when the site map has none with that ID.</returns>
    /// <exception cref="SchemaConflictException">Several entries have the ID.</exception>
    internal SiteMapEntryName? Find(string id) => FindElement(id) is { } element ? NameOf(element) : null;

    /// <summary>Gets what a subarea opens.</summary>
    /// <param name="id">The ID of the subarea.</param>
    /// <returns>The target, or <see langword="null"/> when it has none.</returns>
    internal SiteMapTarget? TargetOf(string id) => Target(Require(id));

    /// <summary>Finds the subareas that open a table.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <returns>Their IDs.</returns>
    internal IReadOnlyList<string> SubareasOf(string table) =>
        [.. Elements().Where(e => string.Equals((string?)e.Attribute("Entity"), table, StringComparison.OrdinalIgnoreCase)).Select(IdOf)];

    /// <summary>Gets the ID of the area of a group or the group of a subarea.</summary>
    /// <param name="id">The ID of the entry.</param>
    /// <returns>The ID of the parent, or <see langword="null"/> for an area.</returns>
    internal string? ParentOf(string id) => FindElement(id)?.Parent is { } parent && parent != _root ? IdOf(parent) : null;

    /// <summary>Checks whether an entry has the texts of a title.</summary>
    /// <param name="id">The ID of the entry.</param>
    /// <param name="title">The texts; languages it does not name are not compared.</param>
    /// <returns><see langword="true"/> when the entry has all of them.</returns>
    internal bool HasTitle(string id, Label title)
    {
        var titles = Titles(Require(id));
        return title.Texts.All(t => titles.GetValueOrDefault(t.Key) == t.Value);
    }

    /// <summary>Adds an entry.</summary>
    /// <param name="kind">The level.</param>
    /// <param name="id">The ID.</param>
    /// <param name="title">The title, if any.</param>
    /// <param name="target">What a subarea opens.</param>
    /// <param name="position">Where it goes.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="InputException">The position does not suit the level of the entry.</exception>
    /// <exception cref="SchemaConflictException">Several entries have the ID the position names.</exception>
    /// <exception cref="DataverseException">The position names an entry that does not exist.</exception>
    internal SiteMapEntryName Add(SiteMapEntryKind kind, string id, Label? title, SiteMapTarget? target, SiteMapPosition position)
    {
        var element = new XElement(ElementName(kind), new XAttribute("Id", id));
        element.Add(Attributes(kind, target));
        if (title is not null)
        {
            SetTitle(element, title);
        }

        Place([element], kind, position);
        return NameOf(element);
    }

    /// <summary>Moves entries of one level, which end up next to each other in the order given.</summary>
    /// <param name="ids">The IDs.</param>
    /// <param name="position">Where they go.</param>
    /// <returns>The entries, or none when they are there already.</returns>
    /// <exception cref="InputException">The entries are of different levels, or the position does not suit them.</exception>
    /// <exception cref="SchemaConflictException">Several entries have one of the IDs.</exception>
    /// <exception cref="DataverseException">An entry does not exist.</exception>
    internal IReadOnlyList<SiteMapEntryName> Move(IReadOnlyList<string> ids, SiteMapPosition position)
    {
        var elements = ids.Select(Require).Distinct().ToList();
        var kind = KindOf(elements[0]);
        if (elements.Find(e => KindOf(e) != kind) is { } other)
        {
            throw new InputException($"Move only entries of one level at a time: {NameOf(elements[0])} and {NameOf(other)} are of different levels.");
        }

        var before = Outline();
        Place(elements, kind, position);
        return before.SequenceEqual(Outline()) ? [] : [.. elements.Select(NameOf)];
    }

    /// <summary>Changes the title of an entry. Languages the title does not name keep their text.</summary>
    /// <param name="id">The ID of the entry.</param>
    /// <param name="title">The new texts.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="SchemaConflictException">Several entries have the ID.</exception>
    /// <exception cref="DataverseException">The entry does not exist.</exception>
    internal SiteMapEntryName SetTitle(string id, Label title)
    {
        var element = Require(id);
        SetTitle(element, title);
        return NameOf(element);
    }

    /// <summary>Removes an entry with everything in it.</summary>
    /// <param name="id">The ID of the entry.</param>
    /// <returns>The entry and what was in it.</returns>
    /// <exception cref="SchemaConflictException">Several entries have the ID.</exception>
    /// <exception cref="DataverseException">The entry does not exist.</exception>
    internal IReadOnlyList<SiteMapEntryName> Remove(string id)
    {
        var element = Require(id);
        IReadOnlyList<SiteMapEntryName> removed = [.. element.DescendantsAndSelf().Where(IsEntry).Select(NameOf)];
        element.Remove();
        return removed;
    }

    private static string KindName(SiteMapEntryKind kind) => kind.ToString().ToLowerInvariant();

    private static SiteMapEntryName NameOf(XElement element) => new(KindOf(element), IdOf(element));

    private static string ElementName(SiteMapEntryKind kind) => kind == SiteMapEntryKind.Subarea ? "SubArea" : kind.ToString();

    private static bool IsEntry(XElement element) => element.Name.LocalName is "Area" or "Group" or "SubArea";

    private static SiteMapEntryKind KindOf(XElement element) => element.Name.LocalName switch
    {
        "Area" => SiteMapEntryKind.Area,
        "Group" => SiteMapEntryKind.Group,
        _ => SiteMapEntryKind.Subarea,
    };

    private static IEnumerable<XElement> Always(IEnumerable<XElement> elements) => elements.Where(e => e.Element(Condition) is null);

    private static string IdOf(XElement element) => (string?)element.Attribute("Id") ?? string.Empty;

    private static SortedDictionary<int, string> Titles(XElement element)
    {
        var titles = new SortedDictionary<int, string>();
        foreach (var title in element.Elements("Titles").Elements("Title"))
        {
            if (int.TryParse((string?)title.Attribute("LCID"), NumberStyles.None, CultureInfo.InvariantCulture, out var language))
            {
                titles[language] = (string?)title.Attribute("Title") ?? string.Empty;
            }
        }

        return titles;
    }

    private static void SetTitle(XElement element, Label title)
    {
        var titles = element.Element("Titles");
        if (titles is null)
        {
            titles = new XElement("Titles");
            if (element.Element(Condition) is { } condition)
            {
                condition.AddAfterSelf(titles);
            }
            else
            {
                element.AddFirst(titles);
            }
        }

        foreach (var (language, text) in title.Texts)
        {
            var lcid = language.ToString(CultureInfo.InvariantCulture);
            var existing = titles.Elements("Title").FirstOrDefault(t => (string?)t.Attribute("LCID") == lcid);
            if (existing is null)
            {
                titles.Add(new XElement("Title", new XAttribute("LCID", lcid), new XAttribute("Title", text)));
            }
            else
            {
                existing.SetAttributeValue("Title", text);
            }
        }
    }

    private static SiteMapTarget? Target(XElement element)
    {
        if ((string?)element.Attribute("Entity") is { Length: > 0 } table)
        {
            return new SiteMapTarget(SiteMapTargetKind.Table, table);
        }

        if ((string?)element.Attribute("DefaultDashboard") is { Length: > 0 } dashboard)
        {
            return new SiteMapTarget(SiteMapTargetKind.Dashboard, Guid.TryParse(dashboard, out var id) ? id.ToString() : dashboard);
        }

        return (string?)element.Attribute("Url") switch
        {
            null or "" => null,
            var url when url.StartsWith(WebResourcePrefix, StringComparison.OrdinalIgnoreCase) =>
                new SiteMapTarget(SiteMapTargetKind.WebResource, url[WebResourcePrefix.Length..]),
            var url => new SiteMapTarget(SiteMapTargetKind.Url, url),
        };
    }

    // the attributes the app designer writes
    private static IEnumerable<XAttribute> Attributes(SiteMapEntryKind kind, SiteMapTarget? target)
    {
        switch (kind)
        {
            case SiteMapEntryKind.Area:
                return [new XAttribute("ShowGroups", "true")];
            case SiteMapEntryKind.Group:
                return [new XAttribute("IsProfile", "false")];
            default:
                IEnumerable<XAttribute> opens = target switch
                {
                    { Kind: SiteMapTargetKind.Table } => [new XAttribute("Entity", target.Value)],
                    { Kind: SiteMapTargetKind.Dashboard } => [new XAttribute("Url", DashboardPage), new XAttribute("DefaultDashboard", target.Value)],
                    { Kind: SiteMapTargetKind.WebResource } => [new XAttribute("Url", WebResourcePrefix + target.Value)],
                    { Kind: SiteMapTargetKind.Url } => [new XAttribute("Url", target.Value)],
                    _ => throw new InputException("A subarea needs something to open."),
                };
                return
                [
                    .. opens,
                    new XAttribute("Client", "All,Outlook,OutlookLaptopClient,OutlookWorkstationClient,Web"),
                    new XAttribute("AvailableOffline", "true"),
                    new XAttribute("PassParams", "false"),
                    new XAttribute("Sku", "All,OnPremise,Live,SPLA"),
                ];
        }
    }

    private IEnumerable<XElement> Elements() => _root.Descendants().Where(IsEntry);

    private List<(string Name, string Id)> Outline() => [.. Elements().Select(e => (e.Name.LocalName, IdOf(e)))];

    private XElement? FindElement(string id)
    {
        var found = Elements().Where(e => string.Equals(IdOf(e), id, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count <= 1
            ? found.FirstOrDefault()
            : throw new SchemaConflictException($"The site map has {found.Count} entries with the ID '{id}', so it is not clear which one is meant. Change them in the app designer.");
    }

    private XElement Require(string id) =>
        FindElement(id) ?? throw new DataverseException($"The site map has no entry '{id}'. List the entries with 'dv app sitemap show'.");

    private void Place(IReadOnlyList<XElement> elements, SiteMapEntryKind kind, SiteMapPosition position)
    {
        if ((position.Before ?? position.After) is { } neighbourId)
        {
            var neighbour = Require(neighbourId);
            if (KindOf(neighbour) != kind)
            {
                throw new InputException($"The {KindName(kind)} cannot go next to {NameOf(neighbour)}: name another {KindName(kind)}.");
            }

            if (elements.Contains(neighbour))
            {
                throw new InputException($"The {NameOf(neighbour)} cannot go next to itself.");
            }

            foreach (var element in elements)
            {
                Detach(element);
                if (position.Before is not null)
                {
                    neighbour.AddBeforeSelf(element);
                }
                else
                {
                    neighbour.AddAfterSelf(element);
                    neighbour = element;
                }
            }

            return;
        }

        var parent = _root;
        if (position.Into is { } parentId)
        {
            parent = Require(parentId);
            if (kind == SiteMapEntryKind.Area || KindOf(parent) != kind - 1)
            {
                throw new InputException(kind == SiteMapEntryKind.Area
                    ? "An area goes next to another area, not into an entry."
                    : $"The {KindName(kind)} goes into {(kind == SiteMapEntryKind.Group ? "an area" : "a group")}, but {NameOf(parent)} is none.");
            }
        }
        else if (kind != SiteMapEntryKind.Area)
        {
            throw new InputException($"Name the {KindName(kind - 1)} the {KindName(kind)} goes into, or the {KindName(kind)} it goes next to.");
        }

        foreach (var element in elements)
        {
            Detach(element);
            parent.Add(element);
        }
    }

    private static void Detach(XElement element)
    {
        if (element.Parent is not null)
        {
            element.Remove();
        }
    }
}
