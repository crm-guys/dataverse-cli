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
    private const string BrokerMode = "broker";
    private const string ClientSecretMode = "client-secret";
    private const string ServiceConnectionMode = "service-connection";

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

    /// <summary>Signs a profile in as <c>dv auth login</c> does, with the login options of the command line.</summary>
    /// <param name="context">The context of the running command.</param>
    /// <param name="profile">The profile to sign in.</param>
    /// <param name="options">The login options of the command.</param>
    /// <param name="clientId">The client ID or alias to use when the command line names none, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the sign-in.</param>
    /// <returns>The profile with its sign-in recorded, saved in the profile store.</returns>
    /// <exception cref="InputException">The options do not fit together, or no client ID is known for a first login.</exception>
    /// <exception cref="AuthenticationException">The sign-in failed.</exception>
    internal static async Task<Profile> LoginAsync(
        CommandContext context,
        Profile profile,
        LoginOptions options,
        string? clientId,
        CancellationToken cancellationToken)
    {
        var rawClientId = context.ParseResult.GetValue(options.ClientId) ?? clientId;
        var tenantId = context.ParseResult.GetValue(options.Tenant);
        var auth = context.Get<AuthenticationService>();

        if (UsesClientSecret(context, profile, options))
        {
            if (context.ParseResult.GetValue(options.AllowUnencrypted))
            {
                throw new InputException("--allow-unencrypted-token-cache applies to interactive sign-in only; client secret sign-in caches no tokens.");
            }

            var id = rawClientId is not null
                ? ClientIds.ParseOwnApp(rawClientId)
                : profile.Auth is { Mode: AuthMode.ClientSecret } previous
                    ? previous.ClientId
                    : throw new InputException("Client secret sign-in needs the client ID of your app registration: pass --client-id <guid>.");
            return await auth.LoginClientSecretAsync(profile, new ClientSecretLogin(id, tenantId), cancellationToken).ConfigureAwait(false);
        }

        var broker = SelectedMode(context, profile, options) == BrokerMode;
        if (broker && context.ParseResult.GetValue(options.AllowUnencrypted))
        {
            throw new InputException("--allow-unencrypted-token-cache applies to sign-in through the browser only; with --mode broker, Windows keeps the tokens.");
        }

        var interactiveId = rawClientId is not null
            ? ClientIds.ParseForInteractive(rawClientId)
            : profile.Auth is { Mode: AuthMode.Interactive or AuthMode.Broker } person
                ? person.ClientId
                : throw new InputException(
                    "Pass --client-id: dv has no app registration of its own yet. Use --client-id <guid> for an app registration of your tenant, "
                    + $"or --client-id {ClientIds.SdkSampleAlias} for the app of Microsoft's Dataverse SDK sample ({ClientIds.SdkSample}), "
                    + $"for example: {CommandFailure.SdkSampleLoginCommand(profile.Name)}");
        var login = new InteractiveLogin(interactiveId, tenantId, context.ParseResult.GetValue(options.AllowUnencrypted)) { UsesBroker = broker };
        return await auth.LoginInteractiveAsync(profile, login, context.Notice, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Tells whether a login signs in with a client secret: by <c>--mode</c>, else by the profile's mode.</summary>
    /// <param name="context">The context of the running command.</param>
    /// <param name="profile">The profile to sign in.</param>
    /// <param name="options">The login options of the command.</param>
    /// <returns><see langword="true"/> for client secret sign-in.</returns>
    internal static bool UsesClientSecret(CommandContext context, Profile profile, LoginOptions options) =>
        SelectedMode(context, profile, options) == ClientSecretMode;

    /// <summary>Describes a sign-in for people.</summary>
    /// <param name="profile">The signed-in profile.</param>
    /// <returns>The sentence.</returns>
    internal static string DescribeLogin(Profile profile)
    {
        var result = Describe(profile.Auth!);
        return result.Account is { } account
            ? $"Signed in profile '{profile.Name}' to {profile.Environment} as {account} (tenant {result.TenantId}, app {result.App})."
            : $"Signed in profile '{profile.Name}' to {profile.Environment} as app {result.App} (tenant {result.TenantId}).";
    }

    private static Command Login(GlobalOptions globals, IServiceProvider services)
    {
        var options = new LoginOptions();
        var command = new Command(
            "login",
            "Sign the profile in through the browser, the Windows sign-in broker or with a client secret, and record how in the profile.");
        options.AddTo(command);
        command.SetHandler(globals, services, async (context, cancellationToken) =>
        {
            var profile = RequireLoginProfile(context);
            var updated = await LoginAsync(context, profile, options, null, cancellationToken).ConfigureAwait(false);
            context.WriteResult(
                new { profile = updated.Name, environment = updated.Environment, auth = Describe(updated.Auth!) },
                output => output.WriteLine(DescribeLogin(updated)));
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
                        if (auth.Mode is InteractiveMode or BrokerMode)
                        {
                            output.WriteLine($"Account:      {auth.Account ?? "(signed out)"}");
                            output.WriteLine($"Token cache:  {TokenCache(auth)}");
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
                + "it signs in with the client secret or service connection on every run. Check it with 'dv auth status'.");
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
        AuthMode.Broker => BrokerMode,
        AuthMode.ClientSecret => ClientSecretMode,
        AuthMode.ServiceConnection => ServiceConnectionMode,
        _ => null,
    };

    private static string SelectedMode(CommandContext context, Profile profile, LoginOptions options) =>
        context.ParseResult.GetValue(options.Mode) ?? ModeName(profile.Auth?.Mode) ?? InteractiveMode;

    private static string TokenCache(AuthDescription auth) =>
        auth.Mode == BrokerMode ? "kept by Windows (sign-in broker)"
        : auth.AllowUnencryptedTokenCache ? "encrypted where possible, else unencrypted (allowed)"
        : "encrypted";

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
    /// <param name="Mode">The mode: <c>interactive</c>, <c>broker</c>, <c>client-secret</c> or <c>service-connection</c>.</param>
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

    /// <summary>The options of <c>dv auth login</c>, which <c>dv init</c> takes as well.</summary>
    internal sealed class LoginOptions
    {
        /// <summary>Gets the option that names the app registration.</summary>
        internal Option<string?> ClientId { get; } = new("--client-id")
        {
            Description = $"The app registration to sign in with: its client ID, or '{ClientIds.SdkSampleAlias}' for the app of Microsoft's Dataverse SDK sample. "
                + "Required on the first login; later logins reuse the profile's app.",
            HelpName = "guid|sdk-sample",
        };

        /// <summary>Gets the option that names the tenant.</summary>
        internal Option<Guid?> Tenant { get; } = new("--tenant")
        {
            Description = "The tenant ID. Defaults to the tenant the environment belongs to.",
            HelpName = "tenant-id",
            CustomParser = ParseTenant,
        };

        /// <summary>Gets the option that chooses the sign-in mode.</summary>
        internal Option<string?> Mode { get; } = CreateMode();

        /// <summary>Gets the option that allows an unencrypted token cache.</summary>
        internal Option<bool> AllowUnencrypted { get; } = new("--allow-unencrypted-token-cache")
        {
            Description = "Where tokens cannot be cached encrypted (Linux without a keyring), cache them unencrypted instead of failing.",
        };

        /// <summary>Tells whether any login option is on the command line.</summary>
        /// <param name="result">The parsed command line.</param>
        /// <returns><see langword="true"/> when at least one login option is given.</returns>
        internal bool AnyGiven(ParseResult result) =>
            result.GetResult(ClientId) is { Implicit: false } || result.GetResult(Tenant) is { Implicit: false }
            || result.GetResult(Mode) is { Implicit: false } || result.GetValue(AllowUnencrypted);

        /// <summary>Adds the options to a command.</summary>
        /// <param name="command">The command.</param>
        internal void AddTo(Command command)
        {
            command.Options.Add(ClientId);
            command.Options.Add(Tenant);
            command.Options.Add(Mode);
            command.Options.Add(AllowUnencrypted);
        }

        private static Option<string?> CreateMode()
        {
            var mode = new Option<string?>("--mode")
            {
                Description = $"'{InteractiveMode}' signs a person in through the browser; '{BrokerMode}' through the Windows sign-in broker, "
                    + "which shows Entra the device, for tenants that require a compliant device (Windows only); "
                    + $"'{ClientSecretMode}' signs an app in with the secret in {EnvironmentVariables.ClientSecret}. "
                    + $"Defaults to the profile's mode, or {InteractiveMode}.",
                HelpName = $"{InteractiveMode}|{BrokerMode}|{ClientSecretMode}",
            };
            mode.AcceptOnlyFromAmong(InteractiveMode, BrokerMode, ClientSecretMode);
            return mode;
        }
    }
}
