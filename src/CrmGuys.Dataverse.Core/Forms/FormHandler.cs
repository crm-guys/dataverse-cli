namespace CrmGuys.Dataverse.Core.Forms;

/// <summary>An event of a form that runs functions of a script.</summary>
public enum FormEvent
{
    /// <summary>The form loads.</summary>
    OnLoad,

    /// <summary>The record is saved.</summary>
    OnSave,

    /// <summary>The value of a column changes.</summary>
    OnChange,

    /// <summary>A tab is expanded or collapsed.</summary>
    TabStateChange,
}

/// <summary>A function that a form calls on an event.</summary>
/// <param name="Event">The event.</param>
/// <param name="Function">The name of the function, such as <c>Contoso.Account.onLoad</c>.</param>
public sealed record FormHandler(FormEvent Event, string Function)
{
    /// <summary>Gets the logical name of the column; set only for <see cref="FormEvent.OnChange"/>.</summary>
    public string? Column { get; init; }

    /// <summary>Gets the name or ID of the tab; set only for <see cref="FormEvent.TabStateChange"/>.</summary>
    public string? Tab { get; init; }

    /// <summary>Gets a value indicating whether the function gets the execution context as its first parameter.</summary>
    public bool PassExecutionContext { get; init; } = true;

    /// <summary>Gets further parameters of the function, separated by commas, or <see langword="null"/> for none.</summary>
    public string? Parameters { get; init; }
}
