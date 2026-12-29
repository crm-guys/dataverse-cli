using System.Xml;
using System.Xml.Linq;

namespace CrmGuys.Dataverse.Core.Forms;

/// <summary>
/// The scripts and event handlers in the <c>formxml</c> of a form. Changes touch only them;
/// everything else stays as it is, also the handlers Microsoft keeps under <c>InternalHandlers</c>.
/// </summary>
internal sealed class FormScripts
{
    private readonly XElement _form;

    /// <summary>Reads a <c>formxml</c>.</summary>
    /// <param name="formXml">The <c>formxml</c>.</param>
    /// <exception cref="XmlException">The value is no XML.</exception>
    internal FormScripts(string formXml) => _form = XElement.Parse(formXml, LoadOptions.PreserveWhitespace);

    /// <summary>Gets the names of the scripts, in the order they load.</summary>
    internal IReadOnlyList<string> Libraries => [.. LibraryElements().Select(l => (string?)l.Attribute("name") ?? string.Empty)];

    /// <summary>Gets the names of the tabs, for messages; the ID and label of a tab without a name.</summary>
    internal IReadOnlyList<string> Tabs =>
    [
        .. _form.Descendants("tab").Select(t => (string?)t.Attribute("name") is { Length: > 0 } name
            ? name
            : $"{(string?)t.Attribute("id")} ('{(string?)t.Elements("labels").Elements("label").FirstOrDefault()?.Attribute("description")}')"),
    ];

    /// <summary>Writes the <c>formxml</c>.</summary>
    /// <returns>The <c>formxml</c> with the changes.</returns>
    internal string ToXml() => _form.ToString(SaveOptions.DisableFormatting);

    /// <summary>Finds the position of a script.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The position from 0, or -1 when the form does not have the script.</returns>
    internal int PositionOf(string name) => Libraries.ToList().FindIndex(l => Same(l, name));

    /// <summary>Adds a script.</summary>
    /// <param name="name">The name.</param>
    /// <param name="first">Whether it loads before the others instead of after them.</param>
    internal void AddLibrary(string name, bool first)
    {
        var library = new XElement("Library", new XAttribute("name", name), new XAttribute("libraryUniqueId", NewId()));
        var list = GetOrAdd(_form, "formLibraries");
        if (first)
        {
            list.AddFirst(library);
        }
        else
        {
            list.Add(library);
        }
    }

    /// <summary>Removes a script.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Whether the form had it.</returns>
    internal bool RemoveLibrary(string name)
    {
        var found = LibraryElements().Where(l => Same((string?)l.Attribute("name"), name)).ToList();
        foreach (var library in found)
        {
            var list = library.Parent!;
            library.Remove();
            RemoveIfEmpty(list);
        }

        return found.Count > 0;
    }

    /// <summary>Lists the functions of a script that the form calls, on any event.</summary>
    /// <param name="library">The name of the script.</param>
    /// <returns>The event and function of each, for messages.</returns>
    internal IReadOnlyList<string> HandlersOf(string library) =>
    [
        .. _form.Descendants("Handler")
            .Where(h => Same((string?)h.Attribute("libraryName"), library))
            .Select(h => (Function: (string?)h.Attribute("functionName"), Event: h.Ancestors("event").FirstOrDefault()))
            .Select(h => (string?)h.Event?.Attribute("attribute") is { } column
                ? $"{h.Function} ({(string?)h.Event?.Attribute("name")} of {column})"
                : $"{h.Function} ({(string?)h.Event?.Attribute("name")})"),
    ];

    /// <summary>Tells whether the form loads a column, so that its change event can occur.</summary>
    /// <param name="column">The logical name.</param>
    /// <returns><see langword="true"/> when the form has a control for it, for a name or address it is part of, or holds it hidden.</returns>
    internal bool HasColumn(string column) => _form.Descendants()
        .Where(e => e.Name.LocalName is "control" or "data")
        .Select(e => (string?)e.Attribute("datafieldname"))
        .OfType<string>()
        .Any(field => Same(field, column) || IsPart(field, column));

    /// <summary>Compares a function with the one the form calls already on the same event.</summary>
    /// <param name="library">The name of the script.</param>
    /// <param name="handler">The function.</param>
    /// <returns>The settings that differ, or <see langword="null"/> when the form does not call the function on that event.</returns>
    internal IReadOnlyList<string>? CompareHandler(string library, FormHandler handler)
    {
        if (HandlerElements(library, handler).FirstOrDefault() is not { } existing)
        {
            return null;
        }

        var differences = new List<string>();
        if ((bool?)existing.Attribute("enabled") == false)
        {
            differences.Add("enabled");
        }

        if (((bool?)existing.Attribute("passExecutionContext") ?? false) != handler.PassExecutionContext)
        {
            differences.Add("passExecutionContext");
        }

        if (((string?)existing.Attribute("parameters") ?? string.Empty) != (handler.Parameters ?? string.Empty))
        {
            differences.Add("parameters");
        }

        return differences;
    }

    /// <summary>Adds a function behind the others of its event.</summary>
    /// <param name="library">The name of the script.</param>
    /// <param name="handler">The function; its tab must be on the form.</param>
    internal void AddHandler(string library, FormHandler handler)
    {
        var target = EventElements(handler).FirstOrDefault();
        if (target is null)
        {
            // what the form editor writes for an event that has no handlers of Microsoft
            target = new XElement(
                "event",
                new XAttribute("name", EventName(handler.Event)),
                new XAttribute("application", false),
                new XAttribute("active", false));
            if (handler.Event == FormEvent.OnChange)
            {
                target.Add(new XAttribute("attribute", handler.Column!));
            }

            GetOrAdd(EventOwner(handler)!, "events").Add(target);
        }

        GetOrAdd(target, "Handlers").Add(new XElement(
            "Handler",
            new XAttribute("functionName", handler.Function),
            new XAttribute("libraryName", library),
            new XAttribute("handlerUniqueId", NewId()),
            new XAttribute("enabled", true),
            new XAttribute("parameters", handler.Parameters ?? string.Empty),
            new XAttribute("passExecutionContext", handler.PassExecutionContext)));
    }

    /// <summary>Removes a function from its event.</summary>
    /// <param name="library">The name of the script.</param>
    /// <param name="handler">The function; its settings do not matter.</param>
    /// <returns>Whether the form called it on that event.</returns>
    internal bool RemoveHandler(string library, FormHandler handler)
    {
        var found = HandlerElements(library, handler).ToList();
        foreach (var element in found)
        {
            // the schema allows no empty <events>
            var containers = element.Ancestors().Take(3).ToList();
            element.Remove();
            containers.ForEach(RemoveIfEmpty);
        }

        return found.Count > 0;
    }

    /// <summary>Tells whether the form has a tab.</summary>
    /// <param name="nameOrId">The name or ID of the tab.</param>
    /// <returns><see langword="true"/> when it has one with that name or ID.</returns>
    internal bool HasTab(string nameOrId) => FindTab(nameOrId) is not null;

    private static string EventName(FormEvent formEvent) => formEvent.ToString().ToLowerInvariant();

    private static string NewId() => Guid.NewGuid().ToString("B");

    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    // a control for a whole name or address also loads the columns it is made of
    private static bool IsPart(string field, string column) => field switch
    {
        "fullname" => column is "firstname" or "middlename" or "lastname",
        "address1_composite" or "address2_composite" or "address3_composite" =>
            column.StartsWith(field[..^"composite".Length], StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    private static XElement GetOrAdd(XElement parent, string name)
    {
        var element = parent.Element(name);
        if (element is null)
        {
            element = new XElement(name);
            parent.Add(element);
        }

        return element;
    }

    private static void RemoveIfEmpty(XElement element)
    {
        if (!element.HasElements)
        {
            element.Remove();
        }
    }

    private IEnumerable<XElement> LibraryElements() => _form.Elements("formLibraries").Elements("Library");

    // the main form that Dataverse creates with a table has a tab without a name
    private XElement? FindTab(string? nameOrId) => Guid.TryParse(nameOrId, out var id)
        ? _form.Descendants("tab").FirstOrDefault(t => Guid.TryParse((string?)t.Attribute("id"), out var tabId) && tabId == id)
        : _form.Descendants("tab").FirstOrDefault(t => nameOrId is not null && Same((string?)t.Attribute("name"), nameOrId));

    private XElement? EventOwner(FormHandler handler) => handler.Event == FormEvent.TabStateChange ? FindTab(handler.Tab) : _form;

    private IEnumerable<XElement> EventElements(FormHandler handler) =>
        (EventOwner(handler)?.Elements("events").Elements("event") ?? [])
            .Where(e => Same((string?)e.Attribute("name"), EventName(handler.Event)))
            .Where(e => handler.Event != FormEvent.OnChange || Same((string?)e.Attribute("attribute"), handler.Column));

    private IEnumerable<XElement> HandlerElements(string library, FormHandler handler) => EventElements(handler)
        .Elements("Handlers")
        .Elements("Handler")
        .Where(h => Same((string?)h.Attribute("libraryName"), library) && (string?)h.Attribute("functionName") == handler.Function);
}
