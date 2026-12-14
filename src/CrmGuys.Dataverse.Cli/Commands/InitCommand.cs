using System.CommandLine;
using System.CommandLine.Parsing;
using System.Globalization;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Publishers;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>
/// The <c>dv init</c> command: sets up a profile with its environment, sign-in, publisher and
/// solution in one run. Every value comes from an option; on a terminal, missing values are asked
/// for. Running it again with the same values changes nothing.
/// </summary>
internal static class InitCommand
{
    private const string CreateNew = "Create a new one";

    /// <summary>Creates <c>dv init</c>.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services)
    {
        var options = new InitOptions();
        var command = new Command(
            "init",
            "Set up a profile: environment, sign-in, publisher and solution. Takes every value as an option; asks for missing ones on a terminal.");
        options.AddTo(command);
        command.SetHandler(globals, services, (context, cancellationToken) => RunAsync(context, options, cancellationToken));
        return command;
    }

    private static async Task RunAsync(CommandContext context, InitOptions options, CancellationToken cancellationToken)
    {
        if (context.Get<ConnectionTargetResolver>().UsesEnvironmentVariables)
        {
            throw new ConfigurationException(
                $"{EnvironmentVariables.EnvironmentUrl} configures runs without a profile; unset it to set up a profile with 'dv init'.",
                [EnvironmentVariables.EnvironmentUrl]);
        }

        var result = context.ParseResult;
        var prompter = context.Get<IPrompter>();
        var store = context.Get<ProfileStore>();

        var (profile, createdProfile) = EnsureProfile(context, options, prompter, store);
        var signedIn = await SignInAsync(context, options, prompter, profile, cancellationToken).ConfigureAwait(false);
        profile = signedIn.Profile;

        var client = context.Connect(ConnectionTarget.ForProfile(new ResolvedProfile(profile, ProfileSource.Option, null)));
        var (solution, createdPublisher, createdSolution) = await EnsureSolutionAsync(context, options, prompter, profile, client, cancellationToken)
            .ConfigureAwait(false);

        profile = profile with
        {
            Solution = new ProfileSolution(solution.UniqueName, solution.Id),
            Publisher = new ProfilePublisher(solution.Publisher.UniqueName, solution.Publisher.Id, solution.Publisher.Prefix),
        };
        store.Update(profile);

        if (result.GetValue(options.Default))
        {
            store.SetDefault(profile.Name);
        }

        var isDefault = ProfileName.Comparer.Equals(store.DefaultProfileName, profile.Name);
        var localFile = result.GetValue(options.Local) ? LocalProfileFile.Write(context.Get<CliSettings>().WorkingDirectory, profile.Name) : null;

        context.WriteResult(
            new
            {
                profile,
                isDefault,
                localFile = localFile?.Path,
                createdProfile,
                signedIn = signedIn.LoggedIn,
                createdPublisher,
                createdSolution,
            },
            output =>
            {
                output.WriteLine($"Profile '{profile.Name}' is set up{(createdProfile ? string.Empty : " (it existed already)")}:");
                output.WriteLine($"  Environment:  {profile.Environment}");
                output.WriteLine($"  Language:     {profile.Language?.ToString(CultureInfo.InvariantCulture) ?? "(the environment's base language)"}");
                output.WriteLine($"  Publisher:    {solution.Publisher.UniqueName} (prefix {solution.Publisher.Prefix}){(createdPublisher ? ", created" : string.Empty)}");
                output.WriteLine($"  Solution:     {solution.UniqueName} {solution.Version}{(createdSolution ? ", created" : string.Empty)}");
                if (isDefault)
                {
                    output.WriteLine("  It is the default profile.");
                }

                if (localFile is not null)
                {
                    output.WriteLine($"  {localFile.Path} selects it here and in every directory below.");
                }
            });
    }

    private static (Profile Profile, bool Created) EnsureProfile(CommandContext context, InitOptions options, IPrompter prompter, ProfileStore store)
    {
        var result = context.ParseResult;
        var name = result.GetValue(options.Name);
        var environment = result.GetValue(options.Environment);
        var language = result.GetValue(options.Language);

        if (name is not null && store.Find(name) is { } existing)
        {
            if (environment is not null && environment != existing.Environment)
            {
                throw new InputException(
                    $"Profile '{existing.Name}' works with {existing.Environment}, not {environment}. Choose another profile name, or delete the profile first.");
            }

            var updated = language is null ? existing : existing with { Language = language };
            if (!ReferenceEquals(updated, existing))
            {
                store.Update(updated);
            }

            return (updated, false);
        }

        environment ??= prompter.CanPrompt
            ? Ask(context, prompter, "Environment URL, such as https://contoso.crm4.dynamics.com", null, ParseEnvironment)
            : throw Missing("--environment", "the environment URL");
        name ??= prompter.CanPrompt
            ? Ask(context, prompter, "Profile name", SuggestName(environment), value => { ProfileName.Validate(value); return value; })
            : throw Missing("<name>", "the profile name");

        if (store.Find(name) is { } chosen)
        {
            return chosen.Environment == environment
                ? (chosen, false)
                : throw new InputException($"Profile '{chosen.Name}' works with {chosen.Environment}, not {environment}.");
        }

        var profile = new Profile(name, environment) { Language = language };
        var isFirst = store.List().Count == 0;
        store.Add(profile);
        if (isFirst)
        {
            store.SetDefault(profile.Name);
        }

        return (profile, true);
    }

    private static async Task<(Profile Profile, bool LoggedIn)> SignInAsync(
        CommandContext context,
        InitOptions options,
        IPrompter prompter,
        Profile profile,
        CancellationToken cancellationToken)
    {
        var auth = context.Get<AuthenticationService>();
        if (!options.Login.AnyGiven(context.ParseResult) && profile.Auth is not null)
        {
            var target = ConnectionTarget.ForProfile(new ResolvedProfile(profile, ProfileSource.Option, null));
            var status = await auth.GetStatusAsync(target, cancellationToken).ConfigureAwait(false);
            if (status.SignedIn)
            {
                return (profile, false);
            }
        }

        string? clientId = null;
        if (context.ParseResult.GetValue(options.Login.ClientId) is null
            && profile.Auth is null
            && !AuthCommands.UsesClientSecret(context, profile, options.Login)
            && prompter.CanPrompt)
        {
            clientId = prompter.Ask(
                $"App registration to sign in with: its client ID, or '{ClientIds.SdkSampleAlias}' for the app of Microsoft's Dataverse SDK sample",
                ClientIds.SdkSampleAlias);
        }

        var updated = await AuthCommands.LoginAsync(context, profile, options.Login, clientId, cancellationToken).ConfigureAwait(false);
        context.Notice(AuthCommands.DescribeLogin(updated));
        return (updated, true);
    }

    private static async Task<(Solution Solution, bool CreatedPublisher, bool CreatedSolution)> EnsureSolutionAsync(
        CommandContext context,
        InitOptions options,
        IPrompter prompter,
        Profile profile,
        DataverseClient client,
        CancellationToken cancellationToken)
    {
        var result = context.ParseResult;
        var solutions = new SolutionService(client);
        var publisherName = result.GetValue(options.Publisher);
        var solutionName = result.GetValue(options.Solution)
            ?? (publisherName is null ? profile.Solution?.UniqueName : null);

        if (solutionName is not null && await solutions.FindAsync(solutionName, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            if (existing.IsManaged)
            {
                throw new InputException($"Solution '{existing.UniqueName}' is managed; choose an unmanaged solution to develop in.");
            }

            if (publisherName is not null && !string.Equals(existing.Publisher.UniqueName, publisherName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InputException($"Solution '{existing.UniqueName}' belongs to publisher '{existing.Publisher.UniqueName}', not '{publisherName}'.");
            }

            return (existing, false, false);
        }

        var (publisher, createdPublisher) = await EnsurePublisherAsync(context, options, prompter, profile, client, publisherName, cancellationToken)
            .ConfigureAwait(false);

        if (solutionName is null && prompter.CanPrompt)
        {
            var candidates = (await solutions.ListAsync(includeManaged: false, cancellationToken).ConfigureAwait(false))
                .Where(s => s.Publisher.Id == publisher.Id)
                .ToList();
            var choice = candidates.Count == 0
                ? candidates.Count
                : prompter.Choose(
                    $"Solution of publisher '{publisher.UniqueName}'",
                    [.. candidates.Select(s => $"{s.UniqueName} {s.Version} ({s.DisplayName})"), CreateNew]);
            if (choice < candidates.Count)
            {
                return (candidates[choice], createdPublisher, false);
            }

            solutionName = Ask(context, prompter, "Unique name of the new solution", null, value => value);
        }

        if (solutionName is null)
        {
            throw Missing("--solution", "the unique name of the solution");
        }

        var displayName = result.GetValue(options.SolutionDisplayName)
            ?? (prompter.CanPrompt
                ? Ask(context, prompter, $"Display name of solution '{solutionName}'", null, value => value)
                : throw new InputException($"Solution '{solutionName}' does not exist: pass --solution-display-name to create it."));
        var created = await solutions.CreateAsync(new NewSolution(solutionName, displayName, publisher), cancellationToken).ConfigureAwait(false);
        return (created, createdPublisher, true);
    }

    private static async Task<(Publisher Publisher, bool Created)> EnsurePublisherAsync(
        CommandContext context,
        InitOptions options,
        IPrompter prompter,
        Profile profile,
        DataverseClient client,
        string? publisherName,
        CancellationToken cancellationToken)
    {
        var result = context.ParseResult;
        var publishers = new PublisherService(client);
        publisherName ??= profile.Publisher?.UniqueName;

        if (publisherName is null && prompter.CanPrompt)
        {
            var candidates = await publishers.ListAsync(cancellationToken).ConfigureAwait(false);
            var choice = prompter.Choose("Publisher", [.. candidates.Select(p => $"{p.UniqueName} (prefix {p.Prefix}, {p.DisplayName})"), CreateNew]);
            if (choice < candidates.Count)
            {
                return (candidates[choice], false);
            }

            publisherName = Ask(context, prompter, "Unique name of the new publisher", null, value => value);
        }

        if (publisherName is null)
        {
            throw Missing("--publisher or --solution", "the publisher, or an existing solution");
        }

        if (await publishers.FindAsync(publisherName, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return (existing, false);
        }

        var displayName = result.GetValue(options.PublisherDisplayName);
        var prefix = result.GetValue(options.PublisherPrefix);
        if ((displayName is null || prefix is null) && !prompter.CanPrompt)
        {
            throw new InputException($"Publisher '{publisherName}' does not exist: pass --publisher-display-name and --publisher-prefix to create it.");
        }

        displayName ??= Ask(context, prompter, $"Display name of publisher '{publisherName}'", null, value => value);
        prefix ??= Ask(context, prompter, "Customization prefix, 2 to 8 lower-case letters and digits", null, value =>
        {
            PublisherRules.ValidatePrefix(value);
            return value;
        });
        var publisher = new NewPublisher(publisherName, displayName, prefix, result.GetValue(options.OptionValuePrefix));
        return (await publishers.CreateAsync(publisher, cancellationToken).ConfigureAwait(false), true);
    }

    private static T Ask<T>(CommandContext context, IPrompter prompter, string question, string? defaultValue, Func<string, T> parse)
    {
        while (true)
        {
            try
            {
                return parse(prompter.Ask(question, defaultValue));
            }
            catch (InputException ex)
            {
                context.Notice(ex.Message);
            }
        }
    }

    private static EnvironmentUrl ParseEnvironment(string value) =>
        EnvironmentUrl.TryParse(value, out var url)
            ? url
            : throw new InputException($"'{value}' is not a valid environment URL: expected https://<host>, for example https://contoso.crm4.dynamics.com.");

    private static string? SuggestName(EnvironmentUrl environment)
    {
        var label = environment.Root.Host.Split('.')[0].ToLowerInvariant();
        return ProfileName.IsValid(label) ? label : null;
    }

    private static InputException Missing(string option, string what) =>
        new($"Pass {option}: {what} is needed, and there is no terminal to ask on.");

    /// <summary>The options of <c>dv init</c>.</summary>
    private sealed class InitOptions
    {
        public Argument<string?> Name { get; } = new("name")
        {
            Description = "The profile to set up. An existing profile is completed; a new one is created.",
            Arity = ArgumentArity.ZeroOrOne,
            CustomParser = ParseName,
        };

        public Option<EnvironmentUrl?> Environment { get; } = new("--environment", "-e")
        {
            Description = "The environment URL of a new profile, for example https://contoso.crm4.dynamics.com.",
            HelpName = "url",
            CustomParser = result =>
            {
                try
                {
                    return ParseEnvironment(result.Tokens[0].Value);
                }
                catch (InputException ex)
                {
                    result.AddError(ex.Message);
                    return null;
                }
            },
        };

        public Option<int?> Language { get; } = LanguageOptions.ProfileLanguage();

        public AuthCommands.LoginOptions Login { get; } = new();

        public Option<string?> Publisher { get; } = new("--publisher")
        {
            Description = "The unique name of the publisher. Created when it does not exist and --publisher-display-name and --publisher-prefix are given.",
            HelpName = "unique-name",
        };

        public Option<string?> PublisherDisplayName { get; } = new("--publisher-display-name")
        {
            Description = "The display name of a publisher to create.",
            HelpName = "name",
        };

        public Option<string?> PublisherPrefix { get; } = new("--publisher-prefix")
        {
            Description = "The customization prefix of a publisher to create: 2 to 8 lower-case letters and digits.",
            HelpName = "prefix",
        };

        public Option<int?> OptionValuePrefix { get; } = new("--option-value-prefix")
        {
            Description = "The option value prefix of a publisher to create, 10000 to 99999. Derived from the customization prefix when omitted.",
            HelpName = "number",
        };

        public Option<string?> Solution { get; } = new("--solution")
        {
            Description = "The unique name of the unmanaged solution to develop in. An existing solution brings its publisher; "
                + "a new one is created with --solution-display-name for the publisher.",
            HelpName = "unique-name",
        };

        public Option<string?> SolutionDisplayName { get; } = new("--solution-display-name")
        {
            Description = "The display name of a solution to create.",
            HelpName = "name",
        };

        public Option<bool> Default { get; } = new("--default")
        {
            Description = "Make the profile the default. The first profile always becomes the default.",
        };

        public Option<bool> Local { get; } = new("--local")
        {
            Description = $"Select the profile for the current directory and below by writing a {LocalProfileFile.FileName} file.",
        };

        public void AddTo(Command command)
        {
            command.Arguments.Add(Name);
            command.Options.Add(Environment);
            command.Options.Add(Language);
            Login.AddTo(command);
            command.Options.Add(Publisher);
            command.Options.Add(PublisherDisplayName);
            command.Options.Add(PublisherPrefix);
            command.Options.Add(OptionValuePrefix);
            command.Options.Add(Solution);
            command.Options.Add(SolutionDisplayName);
            command.Options.Add(Default);
            command.Options.Add(Local);
        }

        private static string? ParseName(ArgumentResult result)
        {
            var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
            if (value is null)
            {
                return null;
            }

            try
            {
                ProfileName.Validate(value);
            }
            catch (InputException ex)
            {
                result.AddError(ex.Message);
            }

            return value;
        }
    }
}
