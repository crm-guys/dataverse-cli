using System.Xml;
using System.Xml.Linq;

namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>Reads and extends the <c>dependencyxml</c> of a web resource, which names what loads along with it.</summary>
internal static class WebResourceDependencies
{
    /// <summary>Adds web resources that are not in the list yet. What is in it stays as it is.</summary>
    /// <param name="xml">The current <c>dependencyxml</c>, or <see langword="null"/> for none.</param>
    /// <param name="required">The names and IDs of the web resources to add.</param>
    /// <returns>The new <c>dependencyxml</c>, or <see langword="null"/> when nothing is missing.</returns>
    /// <exception cref="XmlException">The current value is no XML.</exception>
    internal static string? Add(string? xml, IEnumerable<(string Name, Guid Id)> required)
    {
        var root = string.IsNullOrWhiteSpace(xml) ? new XElement("Dependencies") : XElement.Parse(xml);
        var list = root.Elements("Dependency").FirstOrDefault(e => (string?)e.Attribute("componentType") == "WebResource");
        // the ID in the list is not always that of the web resource: the maker portal writes one of its own
        var present = list?.Elements("Library").Select(e => (string?)e.Attribute("name")).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var missing = required.Where(r => !present.Contains(r.Name)).ToList();
        if (missing.Count == 0)
        {
            return null;
        }

        if (list is null)
        {
            list = new XElement("Dependency", new XAttribute("componentType", "WebResource"));
            root.Add(list);
        }

        list.Add(missing.Select(r => new XElement(
            "Library",
            new XAttribute("name", r.Name),
            new XAttribute("displayName", r.Name),
            new XAttribute("libraryUniqueId", r.Id.ToString("B")))));
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
