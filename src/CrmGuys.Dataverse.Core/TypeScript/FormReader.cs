using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>
/// Works out what is on a form from its <c>formxml</c> and from the business process flows of its
/// table, whose fields are controls on the form too.
/// </summary>
internal sealed partial class FormReader
{
    private const string CustomControl = "F9A8A302-114E-466A-B582-6771B2AE0D92";

    // types that no script can be registered for, and that XrmDefinitelyTyped leaves out too
    private static readonly HashSet<int> SkippedTypes = [9, 10, 11];

    private static readonly string[] AddressColumns = ["line1", "line2", "line3", "city", "stateorprovince", "postalcode", "country"];

    private static readonly Dictionary<int, string> TypeNames = new()
    {
        [0] = "Dashboard", [1] = "AppointmentBook", [2] = "Main", [3] = "MiniCampaignBO", [4] = "Preview", [5] = "Mobile", [6] = "Quick",
        [7] = "QuickCreate", [8] = "Dialog", [12] = "MainInteractionCentric", [100] = "Other", [101] = "MainBackup", [102] = "AppointmentBookBackup",
    };

    private static readonly Dictionary<string, ControlClass> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["B0C6723A-8503-4FD7-BB28-C8A06AC933C2"] = ControlClass.TwoOptions,
        ["67FAC785-CD58-4F9F-ABB3-4B7DDC6ED5ED"] = ControlClass.TwoOptions,
        ["3EF39988-22BB-4F0B-BBBE-64B5A3748AEE"] = ControlClass.Choice,
        ["5D68B988-0661-4DB2-BC3E-17598AD3BE6C"] = ControlClass.Choice,
        ["4AA28AB7-9C13-4F57-A73D-AD894D048B5F"] = ControlClass.MultiChoice,
        ["C3EFE0C3-0EC6-42BE-8349-CBD9079DFD8E"] = ControlClass.Number,
        ["AA987274-CE4E-4271-A803-66164311A958"] = ControlClass.Number,
        ["C6D124CA-7EDA-4A60-AEA9-7FB8D318B68F"] = ControlClass.Number,
        ["533B9E00-756B-4312-95A0-DC888637AC78"] = ControlClass.Number,
        ["0D2C745A-E5A8-4C8F-BA63-C6D3BB604660"] = ControlClass.Number,
        ["CBFB742C-14E7-4A17-96BB-1A13F7F64AA2"] = ControlClass.Lookup,
        ["F3015350-44A2-4AA0-97B5-00166532B5E9"] = ControlClass.Lookup,
        ["270BD3DB-D9AF-4782-9025-509E298DEC0A"] = ControlClass.Lookup,
        ["5B773807-9FB2-42DB-97C3-7A91EFF8ADFF"] = ControlClass.Date,
        ["ADA2203E-B4CD-49BE-9DDF-234642B43B52"] = ControlClass.Text,
        ["6F3FB987-393B-4D2D-859F-9D0F0349B6AD"] = ControlClass.Text,
        ["06375649-C143-495E-A496-C962E5B4488E"] = ControlClass.Text,
        ["E0DECE4B-6FC8-4A8F-A065-082708572369"] = ControlClass.Text,
        ["4273EDBD-AC1D-40D3-9FB2-095C621B552D"] = ControlClass.Text,
        ["71716B6C-711E-476C-8AB8-5D11542BFB47"] = ControlClass.Text,
        ["FD2A7985-3187-444E-908D-6624B21F69C0"] = ControlClass.IFrame,
        ["E7A81278-8635-4D9E-8D4D-59480B391C5B"] = ControlClass.SubGrid,
        ["E616A57F-20E0-4534-8662-A101B5DDF4E0"] = ControlClass.KnowledgeSearch,
        ["5C5600E0-1D6E-4205-A272-BE80DA87FD42"] = ControlClass.QuickView,
        // language, ticker symbol, time zone, map, timer
        ["671A9387-CA5A-4D1E-8AB7-06E39DDCF6B5"] = ControlClass.Basic,
        ["1E1FC551-F7A8-43AF-AC34-A8DC35C7B6D4"] = ControlClass.Basic,
        ["7C624A0B-F59E-493D-9583-638D34759266"] = ControlClass.Basic,
        ["62B0DF79-0464-470F-8AF7-4483CFEA0C7D"] = ControlClass.Basic,
        ["9C5CA0A1-AB4D-4781-BE7E-8DFBE867B87E"] = ControlClass.Basic,
    };

    private readonly Dictionary<string, List<Field>> _processFields;

    /// <summary>Creates the reader.</summary>
    /// <param name="processes">The <c>clientdata</c> of the business process flows.</param>
    internal FormReader(IEnumerable<string> processes)
    {
        _processFields = processes
            .SelectMany(ProcessFields)
            .GroupBy(f => f.Table, f => f.Field)
            .ToDictionary(group => group.Key, group => group.ToList());
    }

    private enum ControlClass
    {
        Other,
        TwoOptions,
        Choice,
        MultiChoice,
        Number,
        Lookup,
        Date,
        Text,
        WebResource,
        IFrame,
        SubGrid,
        KnowledgeSearch,
        QuickView,
        Basic,
    }

    /// <summary>Tells whether types are written for a form.</summary>
    /// <param name="form">The form.</param>
    /// <returns><see langword="false"/> for dashboards, cards and task flows, which run no scripts.</returns>
    internal static bool IsIncluded(FormSource form) => !SkippedTypes.Contains(form.Type);

    /// <summary>Reads a form.</summary>
    /// <param name="source">The form.</param>
    /// <param name="table">Its table.</param>
    /// <returns>What is on the form.</returns>
    /// <exception cref="InputException">The <c>formxml</c> is no XML.</exception>
    internal FormModel Read(FormSource source, TableModel table)
    {
        XElement form;
        try
        {
            form = XElement.Parse(source.FormXml);
        }
        catch (XmlException ex)
        {
            throw new InputException($"Form '{source.Name}' ({source.Id}) of table '{source.Table}' cannot be read: {ex.Message}", ex);
        }

        var columns = table.Columns.ToDictionary(c => c.Name);
        var onForm = FormFields(form, table).ToList();
        List<Field> fields = [.. onForm, .. onForm.SelectMany(AddressParts), .. _processFields.GetValueOrDefault(table.LogicalName) ?? []];
        return new FormModel(
            source.Id,
            source.Table,
            TypeNames.GetValueOrDefault(source.Type) ?? TypeScriptText.Identifier(source.Type.ToString(CultureInfo.InvariantCulture)),
            TypeScriptText.Identifier(source.Name),
            [.. fields.Select(f => Column(f, columns)).OfType<FormColumn>().DistinctBy(c => c.Name).OrderBy(c => c.Name, StringComparer.Ordinal)],
            [.. Controls(fields, columns).OrderBy(c => c.Name, StringComparer.Ordinal)],
            [.. QuickViews(form)],
            [.. Tabs(form)]);
    }

    private static IEnumerable<FormTab> Tabs(XElement form) => form.Descendants("tab")
        .Where(tab => tab.Attribute("name") is not null)
        .Select(tab => new FormTab(
            TypeScriptText.Identifier((string)tab.Attribute("name")!),
            (string)tab.Attribute("name")!,
            [.. tab.Descendants("section").Select(s => (string?)s.Attribute("name")).Where(name => !string.IsNullOrEmpty(name)).OfType<string>().Order(StringComparer.Ordinal)]))
        .OrderBy(tab => tab.TypeName, StringComparer.Ordinal);

    private static IEnumerable<Field> FormFields(XElement form, TableModel table)
    {
        // a custom control stands for the standard control it replaces
        var replaced = form.Descendants("controlDescription")
            .Select(d => (For: (string?)d.Attribute("forControl"), Id: d.Elements("customControl").Select(c => (string?)c.Attribute("id")).FirstOrDefault(id => id is not null)))
            .Where(d => d.For is not null && d.Id is not null)
            .GroupBy(d => d.For!)
            .ToDictionary(group => group.Key, group => group.Last().Id!);

        foreach (var control in form.Descendants("control"))
        {
            if ((string?)control.Attribute("id") is not { } id)
            {
                continue;
            }

            var column = (string?)control.Attribute("datafieldname");
            var parameters = control.Descendants("parameters").ToList();
            var relationship = (string?)control.Attribute("relationship");
            var targets = parameters.Count == 0
                ? table.Relationships.Where(r => r.SchemaName == relationship).Select(r => r.RelatedSetName)
                : parameters.Elements("TargetEntityType").Select(e => e.Value);
            yield return new Field(
                id,
                column,
                Class(id, (string?)control.Attribute("classid"), (string?)control.Attribute("uniqueid"), replaced),
                column is not null && (column == "fullname" || CompositeAddress().IsMatch(column)),
                false,
                Union(targets));
        }
    }

    private static ControlClass Class(string id, string? classId, string? uniqueId, Dictionary<string, string> replaced)
    {
        if (id.StartsWith("WebResource_", StringComparison.Ordinal))
        {
            return ControlClass.WebResource;
        }

        var key = Trim(classId);
        if (string.Equals(key, CustomControl, StringComparison.OrdinalIgnoreCase))
        {
            key = uniqueId is not null && replaced.TryGetValue(uniqueId, out var standard) ? Trim(standard) : string.Empty;
        }

        return Classes.GetValueOrDefault(key);

        static string Trim(string? value) => (value ?? string.Empty).Replace("{", string.Empty, StringComparison.Ordinal).Replace("}", string.Empty, StringComparison.Ordinal);
    }

    // an address in one field also has a control for each of its parts
    private static IEnumerable<Field> AddressParts(Field field)
    {
        if (field.Column is null || CompositeAddress().Match(field.Column) is not { Success: true } match)
        {
            return [];
        }

        var address = $"address{match.Groups[1].Value}_";
        return AddressColumns
            .Select(part => new Field($"{field.Id}_compositionLinkControl_{address}{part}", address + part, ControlClass.Text, true, false, null));
    }

    private static IEnumerable<(string Name, Guid Form)> QuickViews(XElement form)
    {
        foreach (var control in form.Descendants("control"))
        {
            if ((string?)control.Attribute("id") is { } id
                && control.Descendants("parameters").Elements("QuickForms").Select(e => e.Value).FirstOrDefault() is { Length: > 0 } xml
                && XElement.Parse(xml).Descendants("QuickFormId").FirstOrDefault() is { } quickForm
                && Guid.TryParse(quickForm.Value, out var formId))
            {
                yield return (id, formId);
            }
        }
    }

    private static string? Union(IEnumerable<string> names)
    {
        var union = string.Join(" | ", names.Select(TypeScriptText.Literal));
        return union.Length == 0 ? null : union;
    }

    private static string Targets(string? targets, ColumnModel? column) =>
        targets
        ?? (column is null ? "\"NoAttribute\""
            : column.Targets is null ? column.Kind == ColumnKind.Id ? "string" : "\"NoAttributeTargets\""
            : Union(column.Targets) ?? "\"NoTargets\"");

    private static FormColumn? Column(Field field, Dictionary<string, ColumnModel> columns)
    {
        if (string.IsNullOrEmpty(field.Column))
        {
            return null;
        }

        var column = columns.GetValueOrDefault(field.Column);
        var enumType = column is { Kind: ColumnKind.Choice or ColumnKind.MultiChoice } ? column.Type : "number";
        var (kind, type) = field.Class switch
        {
            ControlClass.Choice when column?.Type == "boolean" => (FormColumnKind.Choice, "boolean"),
            ControlClass.Choice => (FormColumnKind.Choice, enumType),
            ControlClass.TwoOptions => (FormColumnKind.Choice, "boolean"),
            ControlClass.MultiChoice => (FormColumnKind.MultiChoice, enumType),
            ControlClass.Number => (FormColumnKind.Number, "number"),
            ControlClass.Lookup => (FormColumnKind.Lookup, Targets(field.Targets, column)),
            ControlClass.Date => (FormColumnKind.Date, "Date"),
            ControlClass.Text => (FormColumnKind.Plain, "string"),
            _ when column?.Kind == ColumnKind.Lookup => (FormColumnKind.Lookup, Targets(field.Targets, column)),
            _ => column?.Type switch
            {
                "boolean" => (FormColumnKind.Choice, "boolean"),
                "string" => (FormColumnKind.Plain, "string"),
                "number" => (FormColumnKind.Number, "number"),
                "Date" => (FormColumnKind.Date, "Date"),
                _ => (FormColumnKind.Plain, "any"),
            },
        };
        return new FormColumn(field.Column, kind, type, field.CanBeNull);
    }

    private static IEnumerable<FormControl> Controls(IEnumerable<Field> fields, Dictionary<string, ColumnModel> columns) => fields
        .Where(f => f.Class != ControlClass.QuickView)
        .GroupBy(f => f.Id)
        .SelectMany(group => group.Select((field, i) =>
        {
            var column = Column(field, columns);
            var name = i == 0 ? field.Id : string.Create(CultureInfo.InvariantCulture, $"{field.Id}{(field.IsProcess ? "_" : string.Empty)}{i}");
            return new FormControl(name, column?.Name, TypeScriptText.OrNull(ControlInterface(field, column, columns), field.CanBeNull), field.IsProcess);
        }));

    private static string ControlInterface(Field field, FormColumn? column, Dictionary<string, ColumnModel> columns)
    {
        var enumType = column?.Kind is FormColumnKind.Choice or FormColumnKind.MultiChoice ? column.Type : "number";
        var targets = Targets(field.Targets, field.Column is null ? null : columns.GetValueOrDefault(field.Column));
        return field.Class switch
        {
            ControlClass.Date => "Xrm.DateControl",
            ControlClass.Choice or ControlClass.TwoOptions => $"Xrm.OptionSetControl<{enumType}>",
            ControlClass.MultiChoice => $"Xrm.MultiSelectOptionSetControl<{enumType}>",
            ControlClass.Number => "Xrm.NumberControl",
            ControlClass.WebResource => "Xrm.WebResourceControl",
            ControlClass.IFrame => "Xrm.IFrameControl",
            ControlClass.SubGrid => $"Xrm.SubGridControl<{targets}>",
            ControlClass.Lookup => $"Xrm.LookupControl<{targets}>",
            ControlClass.KnowledgeSearch => "Xrm.KBSearchControl",
            ControlClass.Basic => Basic(),
            _ => column?.Kind switch
            {
                FormColumnKind.Lookup => $"Xrm.LookupControl<{targets}>",
                FormColumnKind.Choice => $"Xrm.OptionSetControl<{enumType}>",
                FormColumnKind.MultiChoice => $"Xrm.MultiSelectOptionSetControl<{enumType}>",
                FormColumnKind.Number => "Xrm.NumberControl",
                FormColumnKind.Date => "Xrm.DateControl",
                _ => Basic(),
            },
        };

        string Basic() => column switch
        {
            null => "Xrm.BaseControl",
            { Kind: FormColumnKind.Plain, Type: "string" } => "Xrm.StringControl",
            _ => $"Xrm.Control<{column.Interface}>",
        };
    }

    private static IEnumerable<(string Table, Field Field)> ProcessFields(string clientData)
    {
        using var document = JsonDocument.Parse(clientData);
        return Steps(document.RootElement)
            .Where(step => Is(step, "EntityStep") && Text(step, "description") is not null)
            .SelectMany(step => Fields(step).Select(field => (Text(step, "description")!, field)))
            .ToList();

        static IEnumerable<Field> Fields(JsonElement parent) => Steps(parent).SelectMany(step =>
            Is(step, "PageStep") || Is(step, "StageStep") || Is(step, "StepStep") ? Fields(step)
            : Is(step, "ControlStep") && Text(step, "controlId") is { } id && Text(step, "dataFieldName") is { Length: > 0 } column ? [Field(step, id, column)]
            : []);

        static Field Field(JsonElement step, string id, string column)
        {
            var controlClass = Class(id, Text(step, "classId"), null, []);
            var target = controlClass == ControlClass.Lookup && step.TryGetProperty("entity", out var entity) && entity.ValueKind == JsonValueKind.Object
                ? Text(entity, "entityName")
                : null;
            return new Field($"header_process_{column}", column, controlClass, true, true, target is null ? null : TypeScriptText.Literal(target));
        }

        static IEnumerable<JsonElement> Steps(JsonElement parent) =>
            parent.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Object
                && steps.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray()
                : [];

        static bool Is(JsonElement step, string kind) => Text(step, "__class")?.StartsWith(kind, StringComparison.Ordinal) == true;

        static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    [GeneratedRegex(@"^address(\d)_composite$", RegexOptions.CultureInvariant)]
    private static partial Regex CompositeAddress();

    private sealed record Field(string Id, string? Column, ControlClass Class, bool CanBeNull, bool IsProcess, string? Targets);
}
