using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>
/// Where new tables, columns and choices go and how they are named and labelled: the unmanaged
/// solution they are added to, whose publisher gives the customization and option value prefix,
/// and the languages of the environment.
/// </summary>
public sealed class SchemaContext
{
    /// <summary>Creates the context.</summary>
    /// <param name="solution">The unmanaged solution new components are added to, with its publisher.</param>
    /// <param name="languages">The languages labels are checked against.</param>
    /// <exception cref="InputException">The solution is managed.</exception>
    public SchemaContext(Solution solution, LabelLanguages languages)
    {
        ArgumentNullException.ThrowIfNull(solution);
        ArgumentNullException.ThrowIfNull(languages);
        if (solution.IsManaged)
        {
            throw new InputException($"Solution '{solution.UniqueName}' is managed; new components need an unmanaged solution.");
        }

        Solution = solution;
        Languages = languages;
    }

    /// <summary>Gets the solution new components are added to.</summary>
    public Solution Solution { get; }

    /// <summary>Gets the languages labels are checked against.</summary>
    public LabelLanguages Languages { get; }

    /// <summary>Gets the customization prefix that schema names start with.</summary>
    public string Prefix => Solution.Publisher.Prefix;

    /// <summary>Gets the first option value of new choices: the publisher's option value prefix times 10000.</summary>
    public int FirstOptionValue => Solution.Publisher.OptionValuePrefix * 10000;

    /// <summary>Reads the solution, its publisher and the languages of the environment.</summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="solutionUniqueName">The unique name of the unmanaged solution.</param>
    /// <param name="defaultLanguage">The language of label texts given without a language code; the base language when <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The context.</returns>
    /// <exception cref="InputException">The solution is managed, or the default language is not provisioned.</exception>
    /// <exception cref="DataverseException">The solution does not exist, or a request failed.</exception>
    public static async Task<SchemaContext> LoadAsync(DataverseClient client, string solutionUniqueName, int? defaultLanguage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var solution = await new SolutionService(client).GetAsync(solutionUniqueName, cancellationToken).ConfigureAwait(false);
        var languages = await LabelLanguages.LoadAsync(client, defaultLanguage, cancellationToken).ConfigureAwait(false);
        return new SchemaContext(solution, languages);
    }

    /// <summary>Resolves a label text against the environment's languages.</summary>
    /// <param name="text">The label text.</param>
    /// <param name="what">What the label is for, used in messages.</param>
    /// <returns>The label in the shape of the Web API's <c>Label</c> type.</returns>
    /// <exception cref="InputException">The label uses a language that is not provisioned, or lacks the base language.</exception>
    internal Dictionary<string, object?> Label(LabelText text, string what) => Languages.Resolve(text, what).ToMetadata();

    /// <summary>Gets the header that adds a created component to the solution.</summary>
    /// <returns>The request headers.</returns>
    internal Dictionary<string, string> SolutionHeader() => new() { ["MSCRM.SolutionUniqueName"] = Solution.UniqueName };
}
