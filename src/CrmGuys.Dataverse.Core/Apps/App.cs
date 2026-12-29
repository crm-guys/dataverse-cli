namespace CrmGuys.Dataverse.Core.Apps;

/// <summary>A model-driven app in a Dataverse environment.</summary>
/// <param name="Id">The ID.</param>
/// <param name="UniqueName">The unique name, such as <c>cts_sales</c>.</param>
/// <param name="Name">The display name.</param>
/// <param name="IsManaged">Whether it belongs to a managed solution.</param>
public sealed record App(Guid Id, string UniqueName, string Name, bool IsManaged);

/// <summary>The kinds of components that can be added to an app.</summary>
public enum AppComponentKind
{
    /// <summary>A system view.</summary>
    View,

    /// <summary>A form, including dashboards.</summary>
    Form,
}

/// <summary>A view or form that an app can show.</summary>
/// <param name="Kind">The kind of component.</param>
/// <param name="Id">The ID.</param>
/// <param name="Name">The name, in the language of the signed-in user.</param>
/// <param name="Table">The logical name of the table it belongs to, or <see langword="null"/> for a dashboard.</param>
public sealed record AppComponent(AppComponentKind Kind, Guid Id, string Name, string? Table);

/// <summary>The result of adding views and forms to an app, or of its preview.</summary>
/// <param name="App">The app.</param>
/// <param name="Added">The components that were added.</param>
/// <param name="Unchanged">The components the app held already.</param>
/// <param name="Hidden">
/// The components the app stops showing once it is published. An app that selects no view, or no
/// form of a type, for a table shows all of them; from the first selected one on, it shows only
/// the selected ones.
/// </param>
/// <param name="MissingTables">The logical names of tables that have added components but are not in the app themselves.</param>
public sealed record AppChange(
    App App,
    IReadOnlyList<AppComponent> Added,
    IReadOnlyList<AppComponent> Unchanged,
    IReadOnlyList<AppComponent> Hidden,
    IReadOnlyList<string> MissingTables);
