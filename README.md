# dataverse-cli

`dv` is a command-line tool for Microsoft Dataverse. It deploys plugins and web resources, and works with solutions and data, from a developer workstation or a CI/CD pipeline.

> **Status:** early development. No release has been published yet. Profiles, sign-in, publishers and solutions work; deployment of web resources and plugins is still to come. See the [roadmap](docs/roadmap.md) for what is planned.

## Install

`dv` is distributed as a .NET tool on nuget.org (package `CrmGuys.Dataverse.Cli`). It needs the .NET 10 runtime or later.

In a project or pipeline, pin the version in a local tool manifest so every run uses the same build:

```powershell
dotnet new tool-manifest
dotnet tool install CrmGuys.Dataverse.Cli
```

Commit `.config/dotnet-tools.json`. A pipeline then restores the pinned version before using it:

```powershell
dotnet tool restore
dotnet dv --help
```

On a workstation you can install it globally instead:

```powershell
dotnet tool install --global CrmGuys.Dataverse.Cli
dv --help
```

## Usage

### Profiles

A profile names an environment and, optionally, the publisher and solution that later commands use by default. Profiles never contain secrets or tokens.

```powershell
dv profile create dev --environment https://contoso.crm4.dynamics.com
dv profile list
dv profile use dev --global     # make it the default profile
dv profile use dev --local      # select it for this folder and everything below
dv profile delete dev           # signs the profile out first
dv status                       # the profile in use, where it was selected, its environment, publisher and solution
```

The first profile you create becomes the default; pass `--default` to make a later one the default. `dv profile use --local` writes a `.dvprofile` file containing the profile name. Commit it to a repository to select the right profile for everyone working in it.

Every command picks its profile from the first of these that names one:

1. the `--profile <name>` option,
2. the `DV_PROFILE` environment variable,
3. the nearest `.dvprofile` file, looking in the current folder and then in each parent folder,
4. the default profile.

A profile named by one of these that does not exist is an error; `dv` does not fall back to the next one. When `DV_ENVIRONMENT_URL` is set, the run uses no profile at all (see [Pipelines](#pipelines)).

### Authentication

Every profile signs in one of two ways, recorded in the profile by `dv auth login`. `dv` never picks the mode on its own.

| Mode | For | Who acts in Dataverse | Tokens |
|---|---|---|---|
| Interactive | People on a workstation | You, with your own security roles | MSAL's encrypted token cache, one per profile |
| Client secret | Pipelines | An app registration, as a Dataverse application user | Memory only |

```powershell
dv auth login --client-id sdk-sample   # sign the profile in through the browser
dv auth status                         # how the run signs in, and whether it gets a token
dv auth logout                         # remove the profile's tokens and forget the account
```

**Interactive sign-in** opens the system browser. Entra issues every token to an app registration, so `dv auth login` needs one. `dv` has no app registration of its own yet, so the first login of a profile names one with `--client-id`:

- `--client-id sdk-sample` uses the app of Microsoft's Dataverse SDK sample (`51f81489-12ee-4a9e-aaae-a2591f45987d`), which many tenants have approved already.
- `--client-id <guid>` uses another app registration, for example your organization's own: a public client with the redirect URI `http://localhost` and the delegated permission Dynamics CRM `user_impersonation`.

`dv` finds the tenant of the environment by itself; pass `--tenant <tenant-id>` to choose it. The profile stores the app, the tenant and the account that signed in, never a token. Later logins reuse the profile's app, and every other command signs in silently with it. A command never opens the browser: when the sign-in has expired, it fails with `signInRequired` and tells you to run `dv auth login` again. To switch apps, log in again with another `--client-id`.

When the tenant has not approved the app, `dv auth login` stops and prints both ways out, with every value filled in:

```text
error: Tenant 00000000-0000-0000-0000-000000000000 has not approved the app 44444444-4444-4444-4444-444444444444 (AADSTS65001).
An admin of the tenant can approve the app once for every user:
  https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000/adminconsent?client_id=44444444-4444-4444-4444-444444444444
Or sign in with the app of Microsoft's Dataverse SDK sample instead:
  dv auth login --profile dev --client-id sdk-sample
```

Tokens are cached by MSAL in its encrypted cache: with DPAPI on Windows, in the keychain on macOS and in the keyring (libsecret) on Linux. Where no keyring is available, `dv auth login` fails rather than keep tokens unencrypted. Pass `--allow-unencrypted-token-cache` to accept an unencrypted cache file on such a machine; the profile records the choice.

**Client secret sign-in** uses your own app registration, set up as an application user in the environment. `dv` reads the secret only from the environment variable `DV_CLIENT_SECRET` and never stores it; there is no command-line option for it, because command lines end up in logs. `sdk-sample` is refused: a client secret belongs to your app.

```powershell
$env:DV_CLIENT_SECRET = "<secret from your secret store>"
dv auth login --mode client-secret --client-id <app-client-id>
```

### Pipelines

A pipeline needs no profile. These environment variables configure a run completely; set `DV_CLIENT_SECRET` from the pipeline's secret store:

| Variable | Value |
|---|---|
| `DV_ENVIRONMENT_URL` | The environment URL, for example `https://contoso.crm4.dynamics.com` |
| `DV_TENANT_ID` | The tenant ID of the environment |
| `DV_CLIENT_ID` | The client ID of your app registration |
| `DV_CLIENT_SECRET` | Its client secret |

`DV_ENVIRONMENT_URL` switches the run to these variables. It wins over a `.dvprofile` file and the default profile, so a `.dvprofile` committed for developers does not get in the pipeline's way. Selecting a profile with `--profile` or `DV_PROFILE` as well is an error. When a variable is missing or invalid, every command fails with exit code 2 and names it. Check the configuration with `dv auth status`, which gets a token without changing anything.

### Publishers and solutions

```powershell
dv publisher list
dv publisher create --unique-name contoso --display-name "Contoso" --prefix cts

dv solution list                       # unmanaged solutions; add --include-managed for all
dv solution create --unique-name contoso_core --display-name "Contoso Core" --publisher contoso
dv solution select contoso_core        # store the solution and its publisher in the profile
```

`dv publisher create` derives the option value prefix from the customization prefix unless you pass `--option-value-prefix`, so the same prefix always gives the same value. `dv solution create` uses the profile's publisher when `--publisher` is not given.

### Solution versions

```powershell
dv solution version get
dv solution version set 1.2.0.0
dv solution version increment build    # major, minor, build or revision; later parts reset to 0
```

The version commands work on the profile's solution; pass `--solution <unique-name>` for another one.

### Scripting

Every command accepts `--profile` and `--json`. With `--json`, standard output receives exactly one JSON document: the result, or on failure an error object such as `{"error": {"kind": "dataverse", "message": "...", "status": 403, "code": "0x80040220"}}`. Messages for people go to standard error.

| Exit code | Meaning |
|---|---|
| 0 | Success |
| 1 | The command failed, for example a missing profile, a sign-in failure or an error from Dataverse |
| 2 | The command line, an input value or an environment variable is invalid; nothing was changed |

The `kind` of the error object says what failed:

| Kind | Exit code | Meaning |
|---|---|---|
| `usage` | 2 | The command line or an input value is invalid, for example a refused `--client-id` |
| `configuration` | 2 | Environment variables are missing or invalid; `variables` names them |
| `profile` | 1 | No profile is selected, or the selected one does not exist |
| `signInRequired` | 1 | The profile has not signed in, or its sign-in has expired; run `dv auth login` |
| `signInCancelled` | 1 | The sign-in was cancelled in the browser |
| `approvalRequired` | 1 | The tenant has not approved the app; `adminConsentUrl` and `loginCommand` are the ways out |
| `tokenCacheUnavailable` | 1 | No encrypted token cache on this machine, and no opt-in to an unencrypted one |
| `authentication` | 1 | Entra rejected the sign-in, for example an invalid client secret; `entraErrorCode` holds its `AADSTS` code |
| `dataverse` | 1 | Dataverse returned an error; `status` and `code` hold its HTTP status and error code |

Requests that Dataverse throttles (HTTP 429) are retried after the `Retry-After` delay it sends. Server errors, timeouts and network failures are retried only for requests that are safe to repeat.

### Files

`dv` keeps its state in `.dv` in your user profile folder:

| Path | Content |
|---|---|
| `profiles.json` | Profiles and the default profile |
| `affinity/<profile>/<host>` | Dataverse's server affinity cookies, so consecutive runs reach the same server and see each other's changes; runs without a profile use `affinity/_environment/<host>` |

Tokens are not kept in `.dv`. MSAL keeps them per profile, named `dv-<profile>`: on Windows in `%LOCALAPPDATA%\.IdentityService`, encrypted with DPAPI; on macOS in the keychain; on Linux in the keyring, or with `--allow-unencrypted-token-cache` and no keyring in `~/.IdentityService/dv-<profile>.unencrypted.cache`.

## Build from source

Requires the .NET 10 SDK (see `global.json`).

```powershell
dotnet build
dotnet test
dotnet pack -c Release -o artifacts
```

To try a local build as a tool:

```powershell
dotnet tool install --global --add-source ./artifacts CrmGuys.Dataverse.Cli --version 0.0.0-dev
```

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Report security issues as described in [SECURITY.md](SECURITY.md), not in public issues.

## License

[MIT](LICENSE)
