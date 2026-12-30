using System.CommandLine;
using CrmGuys.Dataverse.Core.Choices;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv choice</c> commands.</summary>
internal static class ChoiceCommands
{
    /// <summary>Creates <c>dv choice</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("choice", "Create global choices.") { CreateCommand(globals, services) };

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var name = SchemaOptions.SchemaName("global choice");
        var displayName = SchemaOptions.Label("--display-name", "The display name.", required: true);
        var description = SchemaOptions.Label("--description", "The description.", required: false);
        var options = SchemaOptions.ChoiceOptions(required: true);
        var solution = SchemaOptions.Solution();
        var language = LanguageOptions.CommandLanguage();
        var command = new Command("create", "Create a global choice. An existing global choice is left unchanged.")
        {
            name, displayName, description, options, solution, language,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var result = context.ParseResult;
            var choice = new NewChoice(result.GetRequiredValue(name), result.GetValue(displayName)!, result.GetRequiredValue(options))
            {
                Description = result.GetValue(description),
            };
            var target = context.RequireTarget();
            var client = context.ConnectForChanges(target);
            var schema = await context.LoadSchemaContextAsync(target, client, solution, language, cancellationToken).ConfigureAwait(false);
            var change = await new ChoiceService(client).CreateAsync(choice, schema, cancellationToken).ConfigureAwait(false);

            context.WriteResult(
                new { choice = change.Component, change.Created, change.AddedToSolution, change.Solution },
                output =>
                {
                    output.WriteLine(SchemaOptions.Describe(change, $"global choice '{change.Component.Name}'"));
                    var table = new TextTable("VALUE", "LABEL");
                    foreach (var option in change.Component.Options)
                    {
                        table.Add(option.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), option.Label);
                    }

                    table.Write(output);
                });
        });
        return command;
    }
}
