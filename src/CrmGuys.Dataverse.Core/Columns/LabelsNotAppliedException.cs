using System.Globalization;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>
/// Dataverse accepted a change of a column's labels, but reading the column back shows texts that
/// did not change. The column was not added to the solution.
/// </summary>
public sealed class LabelsNotAppliedException : Exception
{
    /// <summary>Creates the exception with a default message.</summary>
    public LabelsNotAppliedException()
        : base("Dataverse accepted the change of the labels, but did not apply it.")
    {
    }

    /// <summary>Creates the exception.</summary>
    /// <param name="message">Describes the column and the texts that did not change.</param>
    public LabelsNotAppliedException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with the error that caused it.</summary>
    /// <param name="message">Describes the column and the texts that did not change.</param>
    /// <param name="innerException">The error that caused this one.</param>
    public LabelsNotAppliedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for a column read back after the change.</summary>
    /// <param name="table">The logical name of the table.</param>
    /// <param name="column">The logical name of the column.</param>
    /// <param name="labels">The language codes whose text did not change, by label: <c>displayName</c> or <c>description</c>.</param>
    /// <param name="isRenameable">Whether the column's display name may be changed, if Dataverse said.</param>
    /// <param name="isLogical">Whether the column is a logical column, such as <c>owningteam</c>, if Dataverse said.</param>
    public LabelsNotAppliedException(string table, string column, IReadOnlyDictionary<string, IReadOnlyList<int>> labels, bool? isRenameable, bool? isLogical)
        : base(Describe(table, column, labels, isRenameable, isLogical))
    {
        ArgumentNullException.ThrowIfNull(labels);
        Table = table;
        Column = column;
        Labels = labels;
        IsRenameable = isRenameable;
        IsLogical = isLogical;
    }

    /// <summary>Gets the logical name of the table, if known.</summary>
    public string? Table { get; }

    /// <summary>Gets the logical name of the column, if known.</summary>
    public string? Column { get; }

    /// <summary>Gets the language codes whose text did not change, by label: <c>displayName</c> or <c>description</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> Labels { get; } = new Dictionary<string, IReadOnlyList<int>>();

    /// <summary>Gets whether the column's display name may be changed, if Dataverse said.</summary>
    public bool? IsRenameable { get; }

    /// <summary>Gets whether the column is a logical column, such as <c>owningteam</c>, if Dataverse said.</summary>
    public bool? IsLogical { get; }

    private static string Describe(string table, string column, IReadOnlyDictionary<string, IReadOnlyList<int>> labels, bool? isRenameable, bool? isLogical)
    {
        var parts = labels.Select(l => string.Create(
            CultureInfo.InvariantCulture,
            $"the {(l.Key == "displayName" ? "display name" : "description")} in {string.Join(", ", l.Value)}"));
        var logical = isLogical == true ? " It is a logical column (IsLogical is true), whose labels Dataverse keeps." : string.Empty;
        var renameable = isRenameable == false ? " It is not renameable (IsRenameable is false)." : string.Empty;
        return $"Dataverse accepted the change of column '{column}' on table '{table}', but {string.Join(" and ", parts)} did not change.{logical}{renameable}";
    }
}
