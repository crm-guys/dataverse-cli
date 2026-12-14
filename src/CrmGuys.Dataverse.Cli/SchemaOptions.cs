using System.CommandLine;
using System.CommandLine.Parsing;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Options shared by the commands that create tables, columns and choices.</summary>
internal static class SchemaOptions
{
    /// <summary>How labels are written, appended to the description of every label option.</summary>
    internal const string LabelSyntax = "Write translations after '|' as <lcid>=<text>, such as \"Project|1031=Projekt\".";

    /// <summary>Creates the option that names the solution new components go to.</summary>
    /// <returns>The option.</returns>
    internal static Option<string?> Solution() => new("--solution")
    {
        Description = "The unmanaged solution to add the component to; its publisher's prefix must start the schema name. Defaults to the profile's solution.",
        HelpName = "unique-name",
    };

    /// <summary>Creates the option of a schema name.</summary>
    /// <param name="what">What the name is for, such as <c>table</c>.</param>
    /// <returns>The option.</returns>
    internal static Option<string> SchemaName(string what) => new("--schema-name")
    {
        Description = $"The schema name of the {what}: lower case, starting with the publisher's prefix and '_', such as cts_name.",
        HelpName = "name",
        Required = true,
    };

    /// <summary>Creates an option that takes one label.</summary>
    /// <param name="name">The option name, such as <c>--display-name</c>.</param>
    /// <param name="description">What the label is for.</param>
    /// <param name="required">Whether the option is required.</param>
    /// <returns>The option.</returns>
    internal static Option<LabelText?> Label(string name, string description, bool required) => new(name)
    {
        Description = $"{description} {LabelSyntax}",
        HelpName = "label",
        Required = required,
        CustomParser = ParseLabel,
    };

    /// <summary>Creates the option that takes the options of a choice, one label per occurrence.</summary>
    /// <param name="required">Whether at least one option is required.</param>
    /// <returns>The option.</returns>
    internal static Option<List<LabelText>> ChoiceOptions(bool required) => new("--option")
    {
        Description = $"An option of the choice; repeat for each option, in order. Values are numbered from the publisher's option value prefix. {LabelSyntax}",
        HelpName = "label",
        Required = required,
        Arity = required ? ArgumentArity.OneOrMore : ArgumentArity.ZeroOrMore,
        AllowMultipleArgumentsPerToken = false,
        CustomParser = ParseLabels,
    };

    /// <summary>Creates the option of a column's required level.</summary>
    /// <returns>The option.</returns>
    internal static Option<RequiredLevel> RequiredLevel() => new("--required")
    {
        Description = "Whether the column must have a value: none, recommended or required. Defaults to none.",
        HelpName = "none|recommended|required",
        DefaultValueFactory = _ => Core.Schema.RequiredLevel.None,
        CustomParser = result => result.Tokens.Count == 0
            ? Core.Schema.RequiredLevel.None
            : result.Tokens[0].Value.ToLowerInvariant() switch
            {
                "none" => Core.Schema.RequiredLevel.None,
                "recommended" => Core.Schema.RequiredLevel.Recommended,
                "required" => Core.Schema.RequiredLevel.Required,
                var value => Fail<RequiredLevel>(result, $"'{value}' is not a required level: use none, recommended or required."),
            },
    };

    /// <summary>Describes the result of creating a component for people.</summary>
    /// <typeparam name="T">The kind of component.</typeparam>
    /// <param name="change">The result.</param>
    /// <param name="what">The component, such as <c>table 'cts_project'</c>.</param>
    /// <returns>The sentence.</returns>
    internal static string Describe<T>(SchemaChange<T> change, string what) =>
        change.Created ? $"Created {what} in solution '{change.Solution}'."
        : change.AddedToSolution ? $"The {what} exists already; left it unchanged and added it to solution '{change.Solution}'."
        : $"The {what} exists already in solution '{change.Solution}'; left it unchanged.";

    private static LabelText? ParseLabel(ArgumentResult result)
    {
        try
        {
            return LabelText.Parse(result.Tokens[0].Value);
        }
        catch (InputException ex)
        {
            return Fail<LabelText?>(result, ex.Message);
        }
    }

    private static List<LabelText> ParseLabels(ArgumentResult result)
    {
        var labels = new List<LabelText>();
        foreach (var token in result.Tokens)
        {
            try
            {
                labels.Add(LabelText.Parse(token.Value));
            }
            catch (InputException ex)
            {
                return Fail<List<LabelText>>(result, ex.Message);
            }
        }

        return labels;
    }

    private static T Fail<T>(ArgumentResult result, string message)
    {
        result.AddError(message);
        return default!;
    }
}
