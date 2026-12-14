using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Core.Choices;

/// <summary>Writes the options of new choices.</summary>
internal static class ChoiceOptions
{
    /// <summary>
    /// Gets options in the shape of the Web API's <c>OptionMetadata</c>, numbered from the first
    /// option value of the context's publisher.
    /// </summary>
    /// <param name="options">The labels of the options.</param>
    /// <param name="context">The context that gives the first option value and the languages.</param>
    /// <returns>The options.</returns>
    /// <exception cref="InputException">There is no option, or a label is invalid.</exception>
    internal static List<Dictionary<string, object?>> ToMetadata(IReadOnlyList<LabelText> options, SchemaContext context)
    {
        if (options.Count == 0)
        {
            throw new InputException("A choice needs at least one option.");
        }

        return [.. options.Select((label, i) => new Dictionary<string, object?>
        {
            ["Value"] = context.FirstOptionValue + i,
            ["Label"] = context.Label(label, "option"),
        })];
    }
}
