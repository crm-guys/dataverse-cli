using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core.Columns;

/// <summary>The result of changing the labels of an existing column.</summary>
/// <param name="Table">The logical name of the table.</param>
/// <param name="Column">The logical name of the column.</param>
/// <param name="MetadataId">The metadata ID of the column.</param>
/// <param name="DisplayName">The display name texts that were asked for, by language code, or <see langword="null"/> when the display name was left alone.</param>
/// <param name="Description">The description texts that were asked for, by language code, or <see langword="null"/> when the description was left alone.</param>
/// <param name="Changed">Whether the labels were changed; <see langword="false"/> when they had these texts already.</param>
/// <param name="AddedToSolution">Whether the column was added to the solution; <see langword="false"/> when the solution held it already.</param>
/// <param name="TableAddedToSolution">Whether the column's table was added to the solution as a shell.</param>
/// <param name="Solution">The unique name of the solution.</param>
public sealed record ColumnLabelChange(
    string Table,
    string Column,
    Guid MetadataId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? DisplayName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Description,
    bool Changed,
    bool AddedToSolution,
    bool TableAddedToSolution,
    string Solution);
