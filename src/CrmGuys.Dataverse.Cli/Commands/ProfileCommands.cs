using System.CommandLine;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv profile</c> commands.</summary>
internal static class ProfileCommands
{
    /// <summary>Creates <c>dv profile</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("profile", "Manage profiles: named defaults for an environment, publisher and solution.")
        {
            List(globals, services),
            CreateCommand(globals, services),
            Use(globals, services),
            Set(globals, services),
            Delete(globals, services),
        };

    private static Command List(GlobalOptions globals, IServiceProvider services)
    {
        var command = new Command("list", "List all profiles.");
        command.SetHandler(globals, services, context =>
        {
            var store = context.Get<ProfileStore>();
            var profiles = store.List();
            var defaultName = store.DefaultProfileName;
            var active = TryResolve(context);

            context.WriteResult(
                new
                {
                    defaultProfile = defaultName,
                    activeProfile = active?.Profile.Name,
                    profiles,
                },
                output =>
                {
                    if (profiles.Count == 0)
                    {
                        output.WriteLine("No profiles. Create one with: dv profile create <name> --environment <url>");
                        return;
                    }

                    var table = new TextTable("", "NAME", "ENVIRONMENT", "SOLUTION", "READ-ONLY");
                    foreach (var profile in profiles)
                    {
                        var isActive = ProfileName.Comparer.Equals(profile.Name, active?.Profile.Name);
                        var isDefault = ProfileName.Comparer.Equals(profile.Name, defaultName);
                        table.Add(
                            isActive ? "*" : "",
                            isDefault ? $"{profile.Name} (default)" : profile.Name,
                            profile.Environment.ToString(),
                            profile.Solution?.UniqueName,
                            profile.ReadOnly ? "yes" : null);
                    }

                    table.Write(output);
                });
        });
        return command;
    }

    private static Command CreateCommand(GlobalOptions globals, IServiceProvider services)
    {
        var name = new Argument<string>("name") { Description = "The profile name." };
        var environment = new Option<EnvironmentUrl>("--environment", "-e")
        {
            Description = "The environment URL, for example https://contoso.crm4.dynamics.com.",
            HelpName = "url",
            Required = true,
            CustomParser = ParseEnvironmentUrl,
        };
        var makeDefault = new Option<bool>("--default")
        {
            Description = "Make the profile the default. The first profile always becomes the default.",
        };
        var language = LanguageOptions.ProfileLanguage();
        var command = new Command("create", "Create a profile for an environment.") { name, environment, makeDefault, language };
        command.SetHandler(globals, services, context =>
        {
            var store = context.Get<ProfileStore>();
            var profile = new Profile(context.ParseResult.GetRequiredValue(name), context.ParseResult.GetRequiredValue(environment))
            {
                Language = context.ParseResult.GetValue(language),
            };
            var isFirst = store.List().Count == 0;
            store.Add(profile);
            var isDefault = isFirst || context.ParseResult.GetValue(makeDefault);
            if (isDefault)
            {
                store.SetDefault(profile.Name);
            }

            context.WriteResult(
                new { profile, isDefault },
                output =>
                {
                    output.WriteLine($"Created profile '{profile.Name}' for {profile.Environment}.");
                    if (isDefault)
                    {
                        output.WriteLine($"'{profile.Name}' is the default profile.");
                    }
                });
        });
        return command;
    }

    private static Command Use(GlobalOptions globals, IServiceProvider services)
    {
        var name = new Argument<string>("name") { Description = "The profile to use." };
        var global = new Option<bool>("--global")
        {
            Description = "Make the profile the default, used where nothing else selects one.",
        };
        var local = new Option<bool>("--local")
        {
            Description = $"Select the profile for the current directory and below by writing a {LocalProfileFile.FileName} file.",
        };
        var command = new Command("use", "Select a profile, as the default or for the current directory.") { name, global, local };
        command.SetHandler(globals, services, context =>
        {
            var isGlobal = context.ParseResult.GetValue(global);
            var isLocal = context.ParseResult.GetValue(local);
            if (!isGlobal && !isLocal)
            {
                throw new InputException("Pass --global to make the profile the default, --local to select it for the current directory, or both.");
            }

            var store = context.Get<ProfileStore>();
            var profile = store.Get(context.ParseResult.GetRequiredValue(name));
            if (isGlobal)
            {
                store.SetDefault(profile.Name);
            }

            var localFile = isLocal
                ? LocalProfileFile.Write(context.Get<CliSettings>().WorkingDirectory, profile.Name)
                : null;

            context.WriteResult(
                new { profile = profile.Name, isDefault = isGlobal, localFile = localFile?.Path },
                output =>
                {
                    if (isGlobal)
                    {
                        output.WriteLine($"'{profile.Name}' is the default profile.");
                    }

                    if (localFile is not null)
                    {
                        output.WriteLine($"Wrote {localFile.Path}: '{profile.Name}' is selected here and in every directory below.");
                    }
                });

            if (TryResolve(context) is { } active && !ProfileName.Comparer.Equals(active.Profile.Name, profile.Name))
            {
                context.Notice($"Note: {active.SourceDescription} still selects profile '{active.Profile.Name}' here.");
            }
        });
        return command;
    }

    private static Command Set(GlobalOptions globals, IServiceProvider services)
    {
        var language = new Option<string?>("--language")
        {
            Description = "The language code (LCID) of labels given without one, such as 1031; 'base' uses the environment's base language.",
            HelpName = "lcid|base",
        };
        var readOnly = new Option<bool?>("--read-only")
        {
            Description = "With true, every command that changes the environment fails before it sends anything; reading and --dry-run still work. "
                + "This protects against mistakes only: the profile can be changed back, and runs configured by "
                + $"{EnvironmentVariables.EnvironmentUrl} do not use a profile. Real protection is the user's security role in Dataverse.",
            HelpName = "true|false",
            Arity = ArgumentArity.ExactlyOne,
        };
        var command = new Command("set", "Change settings of the profile in use.") { language, readOnly };
        command.SetHandler(globals, services, context =>
        {
            var newLanguage = context.ParseResult.GetValue(language);
            var newReadOnly = context.ParseResult.GetValue(readOnly);
            if (newLanguage is null && newReadOnly is null)
            {
                throw new InputException("Name what to change with --language or --read-only.");
            }

            int? lcid = newLanguage is null || string.Equals(newLanguage, LanguageOptions.Base, StringComparison.OrdinalIgnoreCase)
                ? null
                : LanguageCode.Parse(newLanguage);
            var profile = context.RequireProfile().Profile;
            var updated = profile with
            {
                Language = newLanguage is null ? profile.Language : lcid,
                ReadOnly = newReadOnly ?? profile.ReadOnly,
            };
            context.Get<ProfileStore>().Update(updated);

            context.WriteResult(
                new { profile = updated },
                output =>
                {
                    if (newLanguage is not null)
                    {
                        output.WriteLine(lcid is { } code
                            ? $"Profile '{updated.Name}' writes labels without a language code in {code}."
                            : $"Profile '{updated.Name}' writes labels without a language code in the environment's base language.");
                    }

                    if (newReadOnly is not null)
                    {
                        output.WriteLine(updated.ReadOnly
                            ? $"Profile '{updated.Name}' is read-only: commands that change {updated.Environment} fail."
                            : $"Profile '{updated.Name}' allows changes to {updated.Environment}.");
                    }
                });
        });
        return command;
    }

    private static Command Delete(GlobalOptions globals, IServiceProvider services)
    {
        var name = new Argument<string>("name") { Description = "The profile to delete." };
        var command = new Command("delete", "Delete a profile with its token cache.") { name };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var store = context.Get<ProfileStore>();
            var profile = store.Get(context.ParseResult.GetRequiredValue(name));
            var wasDefault = ProfileName.Comparer.Equals(store.DefaultProfileName, profile.Name);
            context.Get<AffinityStore>().Remove(profile.Name);
            await context.Get<AuthenticationService>().DeleteTokenCacheAsync(profile, cancellationToken).ConfigureAwait(false);
            store.Remove(profile.Name);

            context.WriteResult(
                new { deleted = profile.Name, wasDefault },
                output => output.WriteLine($"Deleted profile '{profile.Name}'."));

            if (wasDefault)
            {
                context.Notice("No default profile is set now. Set one with: dv profile use <name> --global");
            }

            var localFile = TryFindLocalFile(context);
            if (localFile is not null && ProfileName.Comparer.Equals(localFile.ProfileName, profile.Name))
            {
                context.Notice($"Note: {localFile.Path} still selects the deleted profile.");
            }
        });
        return command;
    }

    private static EnvironmentUrl? ParseEnvironmentUrl(System.CommandLine.Parsing.ArgumentResult result)
    {
        var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
        if (EnvironmentUrl.TryParse(value, out var url))
        {
            return url;
        }

        result.AddError($"'{value}' is not a valid environment URL: expected https://<host>, for example https://contoso.crm4.dynamics.com.");
        return null;
    }

    private static ResolvedProfile? TryResolve(CommandContext context)
    {
        try
        {
            return context.ResolveProfile();
        }
        catch (ProfileException ex)
        {
            context.Notice($"Note: {ex.Message}");
            return null;
        }
    }

    private static LocalProfileFile? TryFindLocalFile(CommandContext context)
    {
        try
        {
            return LocalProfileFile.Find(context.Get<CliSettings>().WorkingDirectory);
        }
        catch (ProfileException)
        {
            return null;
        }
    }
}
