using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>A label as the Web API returns it.</summary>
internal sealed class LabelRecord
{
    /// <summary>Gets or sets the texts of every language that has one.</summary>
    [JsonPropertyName("LocalizedLabels")]
    public List<LocalizedLabelRecord>? LocalizedLabels { get; set; }

    /// <summary>Gets or sets the label in the user's language.</summary>
    [JsonPropertyName("UserLocalizedLabel")]
    public LocalizedLabelRecord? UserLocalizedLabel { get; set; }

    /// <summary>Gets the text in the user's language, if there is one.</summary>
    [JsonIgnore]
    public string? Text => UserLocalizedLabel?.Label;

    /// <summary>Gets the text of each language by language code, ordered by language code.</summary>
    /// <param name="label">The label, or <see langword="null"/> when the Web API returned none.</param>
    /// <returns>The texts; empty when there are none.</returns>
    public static IReadOnlyDictionary<int, string> Texts(LabelRecord? label)
    {
        var texts = new SortedDictionary<int, string>();
        foreach (var text in label?.LocalizedLabels ?? [])
        {
            if (text.Label is not null)
            {
                texts[text.LanguageCode] = text.Label;
            }
        }

        return texts;
    }
}

/// <summary>One text of a label as the Web API returns it.</summary>
internal sealed class LocalizedLabelRecord
{
    /// <summary>Gets or sets the text.</summary>
    [JsonPropertyName("Label")]
    public string? Label { get; set; }

    /// <summary>Gets or sets the language code.</summary>
    [JsonPropertyName("LanguageCode")]
    public int LanguageCode { get; set; }
}

/// <summary>A property that has its value in <c>Value</c>, such as <c>RequiredLevel</c> or <c>AttributeTypeName</c>.</summary>
internal sealed class ValueRecord
{
    /// <summary>Gets or sets the value.</summary>
    [JsonPropertyName("Value")]
    public string? Value { get; set; }
}

/// <summary>A managed property that is true or false, such as <c>IsCustomizable</c> or <c>IsRenameable</c>.</summary>
internal sealed class ManagedPropertyRecord
{
    /// <summary>Gets or sets the value.</summary>
    [JsonPropertyName("Value")]
    public bool? Value { get; set; }
}
