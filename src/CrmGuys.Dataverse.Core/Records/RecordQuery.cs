using System.Text.Json;

namespace CrmGuys.Dataverse.Core.Records;

/// <summary>An OData query of the records of one table.</summary>
/// <param name="Table">The logical name of the table.</param>
public sealed record RecordQuery(string Table)
{
    /// <summary>Gets the columns to return; all columns when empty.</summary>
    public IReadOnlyList<string> Select { get; init; } = [];

    /// <summary>Gets the OData filter expression, such as <c>statecode eq 0</c>, if any.</summary>
    public string? Filter { get; init; }

    /// <summary>Gets the OData order, such as <c>createdon desc</c>, if any.</summary>
    public string? OrderBy { get; init; }

    /// <summary>Gets the OData expand expression, if any.</summary>
    public string? Expand { get; init; }

    /// <summary>Gets the most records to return; all records when <see langword="null"/>.</summary>
    public int? Top { get; init; }

    /// <summary>Gets whether records carry formatted values as annotations, such as the label of a choice.</summary>
    public bool FormattedValues { get; init; }

    /// <summary>
    /// Gets whether to read the unpublished versions of forms, views, charts or web resources,
    /// drafts included, instead of the published ones.
    /// </summary>
    public bool Unpublished { get; init; }
}

/// <summary>The records a query returned.</summary>
/// <param name="Table">The logical name of the table.</param>
/// <param name="Records">The records as the Web API returns them.</param>
public sealed record RecordSet(string Table, IReadOnlyList<JsonElement> Records);
