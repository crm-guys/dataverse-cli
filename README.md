# dataverse-cli

`dv` is a command-line tool for Microsoft Dataverse. It deploys plugins and web resources, and works with solutions and data, from a developer workstation or a CI/CD pipeline.

> **Status:** early development. No release has been published yet. Profiles, publishers and solutions work; deployment of web resources and plugins is still to come. See the [roadmap](docs/roadmap.md) for what is planned.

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
dv profile delete dev
dv status                       # the profile in use, where it was selected, its environment, publisher and solution
```

The first profile you create becomes the default; pass `--default` to make a later one the default. `dv profile use --local` writes a `.dvprofile` file containing the profile name. Commit it to a repository to select the right profile for everyone working in it.

Every command picks its profile from the first of these that names one:

1. the `--profile <name>` option,
2. the `DV_PROFILE` environment variable,
3. the nearest `.dvprofile` file, looking in the current folder and then in each parent folder,
4. the default profile.

A profile named by one of these that does not exist is an error; `dv` does not fall back to the next one.

### Signing in

The first command that calls Dataverse for a profile opens the browser to sign in. Until `dv` has its own app registration (see the [roadmap](docs/roadmap.md#phase-2-authentication)), it signs in with the client ID of Microsoft's Dataverse SDK sample, `51f81489-12ee-4a9e-aaae-a2591f45987d`. Tokens are kept only in the encrypted token cache of Azure.Identity, named `dv`; on Linux this needs a keyring (libsecret). Sign-in for pipelines comes with phase 2.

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
| 2 | The command line or an input value is invalid; nothing was changed |

Requests that Dataverse throttles (HTTP 429) are retried after the `Retry-After` delay it sends. Server errors, timeouts and network failures are retried only for requests that are safe to repeat.

### Files

`dv` keeps its state in `.dv` in your user profile folder:

| Path | Content |
|---|---|
| `profiles.json` | Profiles and the default profile |
| `affinity/<profile>/<host>` | Dataverse's server affinity cookies, so consecutive runs reach the same server and see each other's changes |
| `accounts/<profile>.json` | Which account signed in for the profile (no tokens), so later runs sign in without the browser |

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
