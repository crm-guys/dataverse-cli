using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Core.Choices;

/// <summary>A global choice (global option set) in a Dataverse environment.</summary>
/// <param name="Name">The name, such as <c>cts_priority</c>.</param>
/// <param name="MetadataId">The metadata ID.</param>
/// <param name="Options">The options, in their order.</param>
public sealed record Choice(string Name, Guid MetadataId, IReadOnlyList<ChoiceOption> Options);

/// <summary>An option of a choice.</summary>
/// <param name="Value">The stored value.</param>
/// <param name="Label">The label in the user's language, if any.</param>
public sealed record ChoiceOption(int Value, string? Label);

/// <summary>The values of a global choice to create.</summary>
/// <param name="Name">The name; see <see cref="Schema.SchemaNames"/> for the rules.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Options">The labels of the options, in their order; values are numbered from the publisher's option value prefix.</param>
public sealed record NewChoice(string Name, LabelText DisplayName, IReadOnlyList<LabelText> Options)
{
    /// <summary>Gets the description, if any.</summary>
    public LabelText? Description { get; init; }
}
