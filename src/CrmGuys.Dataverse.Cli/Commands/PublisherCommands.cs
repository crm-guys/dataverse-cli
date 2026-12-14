using System.CommandLine;
using System.Globalization;
using CrmGuys.Dataverse.Core.Publishers;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv publisher</c> commands.</summary>
internal static class PublisherCommands
{
    /// <summary>Creates <c>dv publisher</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("publisher", "List and create publishers in the profile's environment.")
        {
            List(globals, services),
            CreateCommand(globals, services),
        };

    private static Command List(GlobalOptions globals, IServiceProvider services)
    {
        var command = new Command("list", "List all publishers.");
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var client = await context.ConnectAsync(context.RequireProfile().Profile, cancellationToken).ConfigureAwait(false);
            var publishers = await new PublisherService(client).ListAsync(cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { publishers }, output =>
            {
                var table = new TextTable("UNIQUE NAME", "PREFIX", "OPTION VALUE PREFIX", "DISPLAY NAME");
                foreach (var p in publishers)
                {
                    table.Add(p.UniqueName, p.Prefix, p.OptionValuePrefix.ToString(CultureInfo.InvariantCulture), p.DisplayName);
                }

                table.Write(output);
            });
        });
        return command;
    }

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var uniqueName = new Option<string>("--unique-name")
        {
            Description = "The unique name: a letter, then letters, digits and '_'.",
            Required = true,
        };
        var displayName = new Option<string>("--display-name") { Description = "The display name.", Required = true };
        var prefix = new Option<string>("--prefix")
        {
            Description = "The customization prefix of schema names: 2 to 8 lower-case letters and digits, starting with a letter.",
            Required = true,
        };
        var optionValuePrefix = new Option<int?>("--option-value-prefix")
        {
            Description = "The prefix of choice option values, 10000 to 99999. Derived from the customization prefix when omitted.",
        };
        var description = new Option<string?>("--description") { Description = "The description." };
        var command = new Command("create", "Create a publisher.") { uniqueName, displayName, prefix, optionValuePrefix, description };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var values = new NewPublisher(
                context.ParseResult.GetRequiredValue(uniqueName),
                context.ParseResult.GetRequiredValue(displayName),
                context.ParseResult.GetRequiredValue(prefix),
                context.ParseResult.GetValue(optionValuePrefix),
                context.ParseResult.GetValue(description));
            var client = await context.ConnectAsync(context.RequireProfile().Profile, cancellationToken).ConfigureAwait(false);
            var publisher = await new PublisherService(client).CreateAsync(values, cancellationToken).ConfigureAwait(false);

            context.WriteResult(new { publisher }, output =>
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Created publisher '{publisher.UniqueName}' with prefix '{publisher.Prefix}' and option value prefix {publisher.OptionValuePrefix}.")));
        });
        return command;
    }
}
