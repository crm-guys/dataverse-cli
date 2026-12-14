using System.CommandLine;
using System.CommandLine.Parsing;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;

namespace CrmGuys.Dataverse.Cli.Commands;

/// <summary>The <c>dv auth</c> commands.</summary>
internal static class AuthCommands
{
    private const string InteractiveMode = "interactive";
    private const string ClientSecretMode = "client-secret";

    /// <summary>Creates <c>dv auth</c> with its subcommands.</summary>
    /// <param name="globals">The global options.</param>
    /// <param name="services">The services of the run.</param>
    /// <returns>The command.</returns>
    internal static Command Create(GlobalOptions globals, IServiceProvider services) =>
        new("auth", "Sign a profile in and out, and check whether a run can sign in.")
        {
            Login(globals, services),
            Logout(globals, services),
            Status(globals, services),
        };

    private static Command Login(GlobalOptions globals, IServiceProvider services)
    {
        var clientId = new Option<string?>("--client-id")
        {
            Description = $"The app registration to sign in with: its client ID, or '{ClientIds.SdkSampleAlias}' for the app of Microsoft's Dataverse SDK sample. "
                + "Required on the first login; later logins reuse the profile's app.",
            HelpName = "guid|sdk-sample",
        };
        var tenant = new Option<Guid?>("--tenant")
        {
            Description = "The tenant ID. Defaults to the tenant the environment belongs to.",
            HelpName = "tenant-id",
            CustomParser = ParseTenant,
        };
        var mode = new Option<string?>("--mode")
        {
            Description = $"'{InteractiveMode}' signs a person in through the browser; '{ClientSecretMode}' signs an app in with the secret in "
                + $"{EnvironmentVariables.ClientSecret}. Defaults to the profile's mode, or {InteractiveMode}.",
            HelpName = $"{InteractiveMode}|{ClientSecretMode}",
        };
        mode.AcceptOnlyFromAmong(InteractiveMode, ClientSecretMode);
        var allowUnencrypted = new Option<bool>("--allow-unencrypted-token-cache")
        {
            Description = "Where tokens cannot be cached encrypted (Linux without a keyring), cache them unencrypted instead of failing.",
        };
        var command = new Command("login", "Sign the profile in, interactively or with a client secret, and record how in the profile.")
        {
            clientId, tenant, mode, allowUnencrypted,
        };
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var profile = RequireLoginProfile(context);
            var rawClientId = context.ParseResult.GetValue(clientId);
            var tenantId = context.ParseResult.GetValue(tenant);
            var auth = context.Get<AuthenticationService>();
            var clientSecret = (context.ParseResult.GetValue(mode) ?? ModeName(profile.Auth?.Mode)) == ClientSecretMode;

            Profile updated;
            if (clientSecret)
            {
                if (context.ParseResult.GetValue(allowUnencrypted))
                {
                    throw new InputException("--allow-unencrypted-token-cache applies to interactive sign-in only; client secret sign-in caches no tokens.");
                }

                var id = rawClientId is not null
                    ? ClientIds.ParseOwnApp(rawClientId)
                    : profile.Auth is { Mode: AuthMode.ClientSecret } previous
                        ? previous.ClientId
                        : throw new InputException("Client secret sign-in needs the client ID of your app registration: pass --client-id <guid>.");
                updated = await auth.LoginClientSecretAsync(profile, new ClientSecretLogin(id, tenantId), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var id = rawClientId is not null
                    ? ClientIds.ParseForInteractive(rawClientId)
                    : profile.Auth is { Mode: AuthMode.Interactive } previous
                        ? previous.ClientId
                        : throw new InputException(
                            "Pass --client-id: dv has no app registration of its own yet. Use --client-id <guid> for an app registration of your tenant, "
                            + $"or --client-id {ClientIds.SdkSampleAlias} for the app of Microsoft's Dataverse SDK sample ({ClientIds.SdkSample}), "
                            + $"for example: {CommandFailure.SdkSampleLoginCommand(profile.Name)}");
                var login = new InteractiveLogin(id, tenantId, context.ParseResult.GetValue(allowUnencrypted));
                updated = await auth.LoginInteractiveAsync(profile, login, context.Notice, cancellationToken).ConfigureAwait(false);
            }

            var result = Describe(updated.Auth!);
            context.WriteResult(
                new { profile = updated.Name, environment = updated.Environment, auth = result },
                output => output.WriteLine(
                    result.Account is { } account
                        ? $"Signed in profile '{updated.Name}' to {updated.Environment} as {account} (tenant {result.TenantId}, app {result.App})."
                        : $"Signed in profile '{updated.Name}' to {updated.Environment} as app {result.App} (tenant {result.TenantId})."));
        });
        return command;
    }

    private static Command Logout(GlobalOptions globals, IServiceProvider services)
    {
        var command = new Command("logout", "Sign the profile out: remove its tokens and forget the account. The app and tenant stay in the profile.");
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var profile = RequireLoginProfile(context);
            var (updated, wasSignedIn) = await context.Get<AuthenticationService>().LogoutAsync(profile, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { profile = updated.Name, wasSignedIn },
                output => output.WriteLine(
                    wasSignedIn ? $"Signed out profile '{updated.Name}'."
                    : updated.Auth?.Mode == AuthMode.ClientSecret ? $"Profile '{updated.Name}' signs in with a client secret, which keeps no tokens to remove."
                    : $"Profile '{updated.Name}' was not signed in."));
        });
        return command;
    }

    private static Command Status(GlobalOptions globals, IServiceProvider services)
    {
        var command = new Command(
            "status",
            "Show how the run signs in and whether it gets a token, without opening the browser. Exits with 0 whenever the state is known; see signedIn.");
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var target = context.RequireTarget();
            var status = await context.Get<AuthenticationService>().GetStatusAsync(target, cancellationToken).ConfigureAwait(false);
            var auth = status.Auth is null ? null : Describe(status.Auth);
            object source = target.Profile is null ? "environmentVariables" : target.Profile.Source;

            context.WriteResult(
                new
                {
                    profile = target.ProfileName,
                    source,
                    environment = target.Environment,
                    auth,
                    signedIn = status.SignedIn,
                    problem = status.Problem,
                    message = status.ProblemMessage,
                },
                output =>
                {
                    output.WriteLine(target.Profile is { } resolved
                        ? $"Profile:      {resolved.Profile.Name} (selected by {resolved.SourceDescription})"
                        : $"Profile:      (none; {EnvironmentVariables.EnvironmentUrl} configures this run)");
                    output.WriteLine($"Environment:  {target.Environment}");
                    if (auth is null)
                    {
                        output.WriteLine("Sign-in:      (not signed in yet)");
                    }
                    else
                    {
                        output.WriteLine($"Sign-in:      {auth.Mode}");
                        output.WriteLine($"App:          {auth.App}");
                        output.WriteLine($"Tenant:       {auth.TenantId}");
                        if (auth.Mode == InteractiveMode)
                        {
                            output.WriteLine($"Account:      {auth.Account ?? "(signed out)"}");
                            output.WriteLine($"Token cache:  {(auth.AllowUnencryptedTokenCache ? "encrypted where possible, else unencrypted (allowed)" : "encrypted")}");
                        }
                    }

                    output.WriteLine(status.SignedIn ? "Signed in:    yes" : $"Signed in:    no; {status.ProblemMessage}");
                });
        });
        return command;
    }

    private static Profile RequireLoginProfile(CommandContext context)
    {
        if (context.Get<ConnectionTargetResolver>().UsesEnvironmentVariables)
        {
            throw new InputException(
                $"{EnvironmentVariables.EnvironmentUrl} configures this run without a profile, which needs no login: "
                + "it signs in with the client secret on every run. Check it with 'dv auth status'.");
        }

        return context.RequireProfile().Profile;
    }

    private static AuthDescription Describe(ProfileAuth auth) => new(
        ModeName(auth.Mode)!,
        auth.ClientId,
        ClientIds.AliasOf(auth.ClientId),
        auth.TenantId,
        auth.Account?.Username,
        auth.AllowUnencryptedTokenCache);

    private static string? ModeName(AuthMode? mode) => mode switch
    {
        AuthMode.Interactive => InteractiveMode,
        AuthMode.ClientSecret => ClientSecretMode,
        _ => null,
    };

    private static Guid? ParseTenant(ArgumentResult result)
    {
        var value = result.Tokens.Count > 0 ? result.Tokens[0].Value : null;
        if (Guid.TryParse(value, out var id) && id != Guid.Empty)
        {
            return id;
        }

        result.AddError($"'{value}' is not a tenant ID: expected a GUID.");
        return null;
    }

    /// <summary>How a run signs in, as <c>dv auth</c> reports it.</summary>
    /// <param name="Mode">The mode: <c>interactive</c> or <c>client-secret</c>.</param>
    /// <param name="ClientId">The client ID of the app.</param>
    /// <param name="ClientAlias">The alias of the client ID, if it has one.</param>
    /// <param name="TenantId">The tenant.</param>
    /// <param name="Account">The account that signed in interactively, if any.</param>
    /// <param name="AllowUnencryptedTokenCache">Whether tokens may be cached unencrypted.</param>
    private sealed record AuthDescription(string Mode, Guid ClientId, string? ClientAlias, Guid TenantId, string? Account, bool AllowUnencryptedTokenCache)
    {
        /// <summary>Gets the app for people: the client ID and its alias.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string App => ClientAlias is null ? ClientId.ToString() : $"{ClientId} ({ClientAlias})";
    }
}
