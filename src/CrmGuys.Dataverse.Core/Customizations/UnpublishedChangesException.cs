namespace CrmGuys.Dataverse.Core.Customizations;

/// <summary>
/// A form, view, chart or web resource to change has an unpublished draft that differs from its
/// published version, possibly someone else's work, and the change would replace it. Nothing was
/// changed.
/// </summary>
public sealed class UnpublishedChangesException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public UnpublishedChangesException()
        : base("The record has unpublished changes.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes the record and its draft.</param>
    public UnpublishedChangesException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes the record and its draft.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public UnpublishedChangesException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for a draft found before a change.</summary>
    /// <param name="table">The logical name of the record's table, such as <c>systemform</c>.</param>
    /// <param name="draft">The draft.</param>
    public UnpublishedChangesException(string table, Draft draft)
        : base(Describe(draft))
    {
        ArgumentNullException.ThrowIfNull(draft);
        Table = table;
        Draft = draft;
    }

    /// <summary>Gets the logical name of the record's table, such as <c>systemform</c>, if known.</summary>
    public string? Table { get; }

    /// <summary>Gets the draft, if known.</summary>
    public Draft? Draft { get; }

    private static string Describe(Draft draft)
    {
        var kind = draft.Kind switch
        {
            DraftKind.Form => "Form",
            DraftKind.View => "View",
            DraftKind.Chart => "Chart",
            _ => "Web resource",
        };
        var name = draft.Name is null ? $"{kind} {draft.Id}" : $"{kind} '{draft.Name}' ({draft.Id})";
        var table = draft.Table is null ? string.Empty : $" of table '{draft.Table}'";
        return $"{name}{table} has unpublished changes to {string.Join(", ", draft.Changed)}, possibly someone else's work. The update would replace them.";
    }
}
