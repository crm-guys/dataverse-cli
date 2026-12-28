namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>The interface of the Client API that a column on a form has.</summary>
internal enum FormColumnKind
{
    /// <summary><c>Xrm.Attribute</c>.</summary>
    Plain,

    /// <summary><c>Xrm.NumberAttribute</c>.</summary>
    Number,

    /// <summary><c>Xrm.DateAttribute</c>.</summary>
    Date,

    /// <summary><c>Xrm.LookupAttribute</c>.</summary>
    Lookup,

    /// <summary><c>Xrm.OptionSetAttribute</c>.</summary>
    Choice,

    /// <summary><c>Xrm.MultiSelectOptionSetAttribute</c>.</summary>
    MultiChoice,
}

/// <summary>A column on a form.</summary>
/// <param name="Name">The logical name.</param>
/// <param name="Kind">The interface it has.</param>
/// <param name="Type">The type argument of the interface.</param>
/// <param name="CanBeNull">Whether it can be missing at run time although it is on the form.</param>
internal sealed record FormColumn(string Name, FormColumnKind Kind, string Type, bool CanBeNull)
{
    /// <summary>Gets the type of the column in the Client API.</summary>
    internal string Interface => TypeScriptText.OrNull(
        Kind switch
        {
            FormColumnKind.Number => "Xrm.NumberAttribute",
            FormColumnKind.Date => "Xrm.DateAttribute",
            FormColumnKind.Lookup => $"Xrm.LookupAttribute<{Type}>",
            FormColumnKind.Choice => $"Xrm.OptionSetAttribute<{Type}>",
            FormColumnKind.MultiChoice => $"Xrm.MultiSelectOptionSetAttribute<{Type}>",
            _ => $"Xrm.Attribute<{Type}>",
        },
        CanBeNull);
}

/// <summary>A control on a form.</summary>
/// <param name="Name">The name <c>getControl</c> finds it by.</param>
/// <param name="Column">The logical name of its column, if it has one that is on the form.</param>
/// <param name="Interface">Its type in the Client API.</param>
/// <param name="IsProcess">Whether it belongs to a business process flow.</param>
internal sealed record FormControl(string Name, string? Column, string Interface, bool IsProcess);

/// <summary>A tab of a form.</summary>
/// <param name="TypeName">The name of its interface.</param>
/// <param name="Name">The name.</param>
/// <param name="Sections">The names of its sections.</param>
internal sealed record FormTab(string TypeName, string Name, IReadOnlyList<string> Sections);

/// <summary>A form.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Table">The logical name of its table.</param>
/// <param name="Type">The name of the form type, such as <c>Main</c>.</param>
/// <param name="Name">The name of its interface.</param>
/// <param name="Columns">The columns, ordered by name.</param>
/// <param name="Controls">The controls, ordered by name.</param>
/// <param name="QuickViews">The names of the quick view controls with the ID of the form each shows.</param>
/// <param name="Tabs">The tabs, ordered by the name of their interface.</param>
internal sealed record FormModel(
    Guid Id,
    string Table,
    string Type,
    string Name,
    IReadOnlyList<FormColumn> Columns,
    IReadOnlyList<FormControl> Controls,
    IReadOnlyList<(string Name, Guid Form)> QuickViews,
    IReadOnlyList<FormTab> Tabs)
{
    /// <summary>Gets a value indicating whether the form is shown inside another one.</summary>
    internal bool IsQuickView => Type == "Quick";

    /// <summary>Gets the namespace of the form.</summary>
    internal string Namespace => $"Form.{TypeScriptText.Identifier(Table)}.{Type}";
}
