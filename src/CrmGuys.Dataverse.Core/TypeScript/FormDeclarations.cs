using static CrmGuys.Dataverse.Core.TypeScript.TypeScriptText;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Writes the types of forms, in the format of XrmDefinitelyTyped.</summary>
/// <param name="forms">All forms that are generated, by ID.</param>
internal sealed class FormDeclarations(IReadOnlyDictionary<Guid, FormModel> forms)
{
    /// <summary>Writes the types of a form.</summary>
    /// <param name="form">The form.</param>
    /// <returns>The lines.</returns>
    internal IEnumerable<string> Form(FormModel form)
    {
        // a quick view form has no header and footer at run time
        var controls = form.Controls
            .Where(c => !form.IsQuickView || !(c.Name.StartsWith("header_", StringComparison.Ordinal) || c.Name.StartsWith("footer_", StringComparison.Ordinal)))
            .ToList();
        var columnsWithControl = controls.Select(c => c.Column).OfType<string>().ToHashSet();
        var columns = form.Columns.Where(c => !form.IsQuickView || columnsWithControl.Contains(c.Name));

        return Block(
            $"declare namespace {form.Namespace}",
            [
                .. Block($"namespace {form.Name}",
                [
                    .. Block("namespace Tabs", form.Tabs.SelectMany(tab => Interface(
                        tab.TypeName, "Xrm.SectionCollectionBase", Collection(tab.Sections.Select(s => (s, "Xrm.PageSection")), "Xrm.PageSection")))),
                    .. form.IsQuickView
                        ? []
                        : Interface("Attributes", "Xrm.AttributeCollectionBase", Collection(form.Columns.Select(c => (c.Name, c.Interface)), "Xrm.Attribute<any>")),
                    .. Interface("Controls", "Xrm.ControlCollectionBase", Collection(controls.Select(c => (c.Name, c.Interface)), "Xrm.BaseControl")),
                    .. form.IsQuickView
                        ? []
                        : Interface("QuickViewForms", "Xrm.QuickViewFormCollectionBase", Collection(form.QuickViews.Select(q => (q.Name, QuickView(q.Form))), "Xrm.QuickViewFormBase")),
                    .. Interface("Tabs", "Xrm.TabCollectionBase", Collection(
                        form.Tabs.Select(t => (t.Name, $"Xrm.PageTab<Tabs.{t.TypeName}>")), "Xrm.PageTab<Xrm.Collection<Xrm.PageSection>>")),
                ]),
                .. Interface(
                    form.Name,
                    form.IsQuickView
                        ? $"Xrm.QuickViewForm<{form.Name}.Tabs,{form.Name}.Controls>"
                        : $"Xrm.PageBase<{form.Name}.Attributes,{form.Name}.Tabs,{form.Name}.Controls,{form.Name}.QuickViewForms>",
                    [
                        .. columns.Select(c => $"getAttribute(attributeName: {Literal(c.Name)}): {c.Interface}"),
                        "getAttribute(attributeName: string): undefined",
                        "getAttribute(delegateFunction: Xrm.Collection.MatchingDelegate<Xrm.Attribute<any>>): Xrm.Attribute<any>[]",
                        .. controls.Select(c => $"getControl(controlName: {Literal(c.Name)}): {c.Interface}"),
                        "getControl(controlName: string): undefined",
                        "getControl(delegateFunction: Xrm.Collection.MatchingDelegate<Xrm.Control<any>>): Xrm.Control<any>[]",
                    ]),
            ]);
    }

    private static IEnumerable<string> Collection(IEnumerable<(string Name, string Type)> items, string itemType) =>
    [
        .. items.Select(i => $"get(name: {Literal(i.Name)}): {i.Type}"),
        "get(name: string): undefined",
        $"get(): {itemType}[]",
        $"get(index: number): {itemType}",
        $"get(chooser: (item: {itemType}, index: number) => boolean): {itemType}[]",
    ];

    private string QuickView(Guid id) => forms.TryGetValue(id, out var form) ? $"{form.Namespace}.{form.Name}" : "Xrm.QuickViewFormBase";
}
