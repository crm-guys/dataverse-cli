namespace CrmGuys.Dataverse.Core.Labels;

/// <summary>A label as Dataverse stores it: one text per language code. Create it with <see cref="LabelLanguages.Resolve"/>.</summary>
public sealed class Label
{
    internal Label(IReadOnlyDictionary<int, string> texts) => Texts = texts;

    /// <summary>Gets the texts, keyed by language code.</summary>
    public IReadOnlyDictionary<int, string> Texts { get; }

    /// <summary>Gets the label in the shape of the Web API's <c>Label</c> type.</summary>
    /// <returns>The label with its localized labels.</returns>
    internal Dictionary<string, object?> ToMetadata() => new()
    {
        ["LocalizedLabels"] = Texts
            .Select(t => new Dictionary<string, object?> { ["Label"] = t.Value, ["LanguageCode"] = t.Key })
            .ToList(),
    };
}
