using System.Globalization;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Labels;

/// <summary>
/// The languages of an environment that labels are checked against: its base language, the
/// languages provisioned in it, and the language of label texts given without a language code.
/// </summary>
public sealed class LabelLanguages
{
    /// <summary>Creates the languages.</summary>
    /// <param name="baseLanguage">The base language of the environment.</param>
    /// <param name="provisioned">The languages provisioned in the environment, including the base language.</param>
    /// <param name="defaultLanguage">The language of label texts given without a language code; the base language when <see langword="null"/>.</param>
    /// <exception cref="InputException">The default language is not provisioned.</exception>
    public LabelLanguages(int baseLanguage, IEnumerable<int> provisioned, int? defaultLanguage)
    {
        ArgumentNullException.ThrowIfNull(provisioned);
        BaseLanguage = baseLanguage;
        Provisioned = new SortedSet<int>(provisioned) { baseLanguage };
        DefaultLanguage = defaultLanguage ?? baseLanguage;
        if (!Provisioned.Contains(DefaultLanguage))
        {
            throw new InputException(string.Create(
                CultureInfo.InvariantCulture,
                $"Language {DefaultLanguage} is not provisioned in the environment; provisioned are {string.Join(", ", Provisioned)}."));
        }
    }

    /// <summary>Gets the base language of the environment.</summary>
    public int BaseLanguage { get; }

    /// <summary>Gets the languages provisioned in the environment.</summary>
    public IReadOnlySet<int> Provisioned { get; }

    /// <summary>Gets the language of label texts given without a language code.</summary>
    public int DefaultLanguage { get; }

    /// <summary>Reads the base and provisioned languages of an environment.</summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="defaultLanguage">The language of label texts given without a language code; the base language when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The languages.</returns>
    /// <exception cref="InputException">The default language is not provisioned in the environment.</exception>
    /// <exception cref="DataverseException">A request failed.</exception>
    public static async Task<LabelLanguages> LoadAsync(DataverseClient client, int? defaultLanguage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var organizations = await client.GetCollectionAsync<OrganizationRecord>("organizations?$select=languagecode", cancellationToken).ConfigureAwait(false);
        var baseLanguage = organizations.Count > 0
            ? organizations[0].LanguageCode
            : throw new DataverseException("Dataverse returned no organization to read the base language from.");
        var provisioned = await client.GetAsync<ProvisionedLanguages>("RetrieveProvisionedLanguages()", cancellationToken).ConfigureAwait(false);
        return new LabelLanguages(baseLanguage, provisioned.Languages, defaultLanguage);
    }

    /// <summary>
    /// Resolves a label text to the label Dataverse stores: the default text in the default
    /// language plus the translations. Every language must be provisioned, and the label must
    /// have a text in the base language, which Dataverse requires.
    /// </summary>
    /// <param name="text">The label text.</param>
    /// <param name="what">What the label is for, used in messages, such as <c>display name</c>.</param>
    /// <returns>The label.</returns>
    /// <exception cref="InputException">A language is not provisioned, appears twice, or the base language is missing.</exception>
    public Label Resolve(LabelText text, string what)
    {
        var label = ResolveChange(text, what);
        if (!label.Texts.ContainsKey(BaseLanguage))
        {
            throw new InputException(string.Create(
                CultureInfo.InvariantCulture,
                $"The {what} '{text}' needs a text in {BaseLanguage}, the base language of the environment: add |{BaseLanguage}=<text>."));
        }

        return label;
    }

    /// <summary>
    /// Resolves a label text for a change of an existing label: the default text in the default
    /// language plus the translations. Every language must be provisioned. The base language may
    /// be left out, because Dataverse keeps the texts of the languages a change does not name.
    /// </summary>
    /// <param name="text">The label text.</param>
    /// <param name="what">What the label is for, used in messages, such as <c>display name</c>.</param>
    /// <returns>The texts to change.</returns>
    /// <exception cref="InputException">A language is not provisioned or appears twice.</exception>
    public Label ResolveChange(LabelText text, string what)
    {
        ArgumentNullException.ThrowIfNull(text);
        var texts = new SortedDictionary<int, string> { [DefaultLanguage] = text.Text };
        foreach (var (lcid, translation) in text.Translations)
        {
            if (!texts.TryAdd(lcid, translation))
            {
                throw new InputException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The {what} '{text}' has a second {lcid} text, but its first part is already in {lcid}, the default language."));
            }
        }

        var missing = texts.Keys.Where(l => !Provisioned.Contains(l)).ToList();
        if (missing.Count > 0)
        {
            throw new InputException(string.Create(
                CultureInfo.InvariantCulture,
                $"The {what} '{text}' uses language {string.Join(", ", missing)}, which is not provisioned in the environment; provisioned are {string.Join(", ", Provisioned)}."));
        }

        return new Label(texts);
    }

    private sealed class OrganizationRecord
    {
        [JsonPropertyName("languagecode")]
        public int LanguageCode { get; set; }
    }

    private sealed class ProvisionedLanguages
    {
        [JsonPropertyName("RetrieveProvisionedLanguages")]
        public List<int> Languages { get; set; } = [];
    }
}
