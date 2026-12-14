using System.CommandLine;
using System.CommandLine.Parsing;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Labels;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Options that name the language of labels.</summary>
internal static class LanguageOptions
{
    /// <summary>The value of <c>dv profile set --language</c> that selects the environment's base language.</summary>
    internal const string Base = "base";

    /// <summary>Creates the option that stores a label language in a profile.</summary>
    /// <returns>The option.</returns>
    internal static Option<int?> ProfileLanguage() => new("--language")
    {
        Description = "The language code (LCID) of labels given without one, such as 1031. Defaults to the environment's base language.",
        HelpName = "lcid",
        CustomParser = Parse,
    };

    /// <summary>Creates the option that sets the label language of one command.</summary>
    /// <returns>The option.</returns>
    internal static Option<int?> CommandLanguage() => new("--language")
    {
        Description = "The language code (LCID) of the first part of each label. Defaults to the profile's language, else the environment's base language.",
        HelpName = "lcid",
        CustomParser = Parse,
    };

    private static int? Parse(ArgumentResult result)
    {
        var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
        try
        {
            return LanguageCode.Parse(value);
        }
        catch (InputException ex)
        {
            result.AddError(ex.Message);
            return null;
        }
    }
}
