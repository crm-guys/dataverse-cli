namespace CrmGuys.Dataverse.Core.Forms;

/// <summary>A type of form that runs scripts. The values are those of the column <c>type</c>.</summary>
public enum FormType
{
    /// <summary>A main form.</summary>
    Main = 2,

    /// <summary>A quick create form.</summary>
    QuickCreate = 7,
}

/// <summary>A form of a table.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Name">The name, in the language of the signed-in user.</param>
/// <param name="Type">The type.</param>
/// <param name="Table">The logical name of the table.</param>
/// <param name="IsManaged">Whether it belongs to a managed solution.</param>
public sealed record Form(Guid Id, string Name, FormType Type, string Table, bool IsManaged);

/// <summary>What happens to a form.</summary>
public enum FormChangeAction
{
    /// <summary>A script is added.</summary>
    AddLibrary,

    /// <summary>A function is registered for an event.</summary>
    AddHandler,

    /// <summary>A script is removed.</summary>
    RemoveLibrary,

    /// <summary>A function is no longer called on an event.</summary>
    RemoveHandler,
}

/// <summary>The result of changing the scripts of a form, or of its preview.</summary>
/// <param name="Form">The form.</param>
/// <param name="Library">The name of the script.</param>
/// <param name="Handler">The function, or <see langword="null"/> when only the script was asked for.</param>
/// <param name="Changes">What changed; empty when the form was as asked for already.</param>
/// <param name="Differences">
/// What the form had already but with other settings, and was left as it is: <c>position</c> of a
/// script; <c>enabled</c>, <c>passExecutionContext</c> or <c>parameters</c> of a function.
/// </param>
/// <param name="HadDraft">Whether the form had unpublished changes before; publishing takes them live too.</param>
public sealed record FormChange(
    Form Form,
    string Library,
    FormHandler? Handler,
    IReadOnlyList<FormChangeAction> Changes,
    IReadOnlyList<string> Differences,
    bool HadDraft);
