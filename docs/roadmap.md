# Roadmap

Much of the community tooling for Dataverse development is no longer actively maintained (spkl and Daxif among others). `dv` replaces it with one maintained tool: deploy plugins and web resources, and work with solutions and data, from a workstation or a pipeline.

Most of the code is not written from scratch. It is ported from two internal prototypes:

- the **schema prototype**: a small, cleanly layered CLI for profiles, publishers, solutions, tables, columns, choices and records;
- the **deployment prototype**: a much larger CLI whose plugin sync and web resource push are worth keeping, while most of the rest is out of scope.

Ported code is reviewed and reworked as described below, never copied as is: neither prototype was written for public use.

## Principles

- **Pipeline first.** Every command runs non-interactively, configured by options and environment variables. Interactive prompts are a convenience on a workstation, never the only way.
- **Idempotent.** Deploying the same input twice changes nothing the second time. Deployment commands support `--dry-run`, which reports the changes without making them.
- **Machine-readable.** Every command supports `--json`. Exit codes are reliable: zero means success, anything else means failure.
- **Secure by default.** See [Authentication](#phase-2-authentication). No telemetry of any kind.
- **Generic.** No defaults specific to one company or project: no hard-coded base classes, publisher prefixes or label languages.
- **Small scope.** `dv` covers what existing tools do not cover well and composes with `pac` for the rest. See [Out of scope](#out-of-scope).

## Phase 0: skeleton (done)

- Repository, build configuration, solution with `Core` and `Cli` projects plus tests.
- `dv` packs and runs as a .NET tool (`CrmGuys.Dataverse.Cli`) targeting .NET 10.
- CI on Linux and Windows; tag-triggered release to nuget.org with trusted publishing.

## Phase 1: foundation

Ported from the schema prototype:

- **Profiles:** named profiles holding environment URL, solution and publisher; a profile file in a folder that selects the profile for everything run below it; `dv profile list|create|use|delete` and `dv status`.
- **Web API client:** typed errors carrying Dataverse's error code and message; retry with backoff on 429 and 503 that honours `Retry-After`. Built on `Microsoft.Extensions.Http.Resilience`.
- **Global options:** `--profile` and `--json`.
- **Publishers and solutions:** `dv publisher list|create`, `dv solution list|create|select`, `dv solution version get|set|increment`.

Changes while porting:

- Move from `System.CommandLine` 2.0 beta 4 to the current release; the API changed substantially.
- Drop the separate contracts assembly. Interfaces live next to their implementations in `Core`.
- Replace the hand-rolled token cache and interactive-only login with the authentication layer of phase 2.
- Unit tests for every ported service, against a fake `HttpMessageHandler`.

Also taken from the deployment prototype's HTTP gateway:

- **Server affinity across runs.** Dataverse pins a client to one server with affinity cookies, but each `dv` run is a new process. Without the cookies, consecutive runs can land on different servers, and a write from one run is not always visible to the next (a table created by one command missing for the column added by the next). `dv` keeps the cookies per profile and host and sends them on every call.
- Its throttling handling, where it improves on the schema prototype's client.

## Phase 2: authentication

Rewritten, not ported. Built on `Azure.Identity`, with the credential chosen explicitly per profile or by environment variable, never guessed:

| Mode | For | Credential |
|---|---|---|
| Interactive browser | Workstations | `InteractiveBrowserCredential` |
| Device code | Headless sessions, SSH | `DeviceCodeCredential` |
| Azure CLI | Reusing `az login`, Azure DevOps `AzureCLI@2` task | `AzureCliCredential` |
| Workload identity federation (Azure DevOps) | Pipelines with a federated service connection | `AzurePipelinesCredential` |
| Workload identity federation (GitHub Actions) | Workflows with OIDC | `ClientAssertionCredential` |
| Managed identity | Self-hosted agents running in Azure | `ManagedIdentityCredential` |
| Client certificate | Pipelines without federation | `ClientCertificateCredential` |
| Client secret | Pipelines without federation | `ClientSecretCredential` |

Commands: `dv auth login|logout|status`.

Rules:

- **Tokens** are cached only in MSAL's encrypted persistent cache. `dv` writes no token files of its own. Where the platform offers no encryption (Linux without a keyring), `dv` does not persist tokens unless the user explicitly opts in.
- **Secrets** (client secrets, certificate passwords) come from environment variables or the pipeline's secret store. `dv` never writes them to disk, and profiles never contain them.
- **Own app registration.** `dv` signs in with its own multi-tenant public client app registration, which a customer's admin can review and consent to. Customers who require their own registration pass `--client-id`. `dv` never borrows the client ID of another application (such as the Azure CLI's).
- **No MFA shortcuts.** `dv` does not store MFA seeds, generate one-time codes, or renew sign-ins to outlast the tenant's session policies.

## Phase 3: plugin deployment

Ported from the deployment prototype's plugin sync:

- Compare the plugin assembly with what is registered in Dataverse, then apply the difference: assembly create or update, plugin types, steps, images, solution components.
- Match existing steps by stage within a (type, message, table) group, and never treat a Custom API's implementation step as stale.
- Remove steps the assembly no longer defines only with an explicit `--prune`.

Changes while porting:

- **Public registration contract.** The prototype reads registrations from one company's plugin base class. `dv` needs a contract anyone can use: either attributes distributed as a source-only NuGet package (so plugin assemblies gain no runtime dependency), or a registration manifest file in the repository. To be decided before implementation.
- **Never execute customer code.** Read the assembly with `MetadataLoadContext` instead of loading it and calling into it. This also removes the dependency on the .NET Framework SDK assemblies.
- **Plugin packages:** support assemblies with dependencies (plugin packages) as well as classic single assemblies.
- `--dry-run` and `--json` output of the planned changes.

Commands: `dv plugin deploy`, `dv plugin list`; reading plugin trace logs (`dv plugin trace`) is ported too.

## Phase 4: web resource deployment

Ported from the deployment prototype's web resource push:

- Create or update a web resource, deriving its type from the file extension; skip files whose content is unchanged.
- Treat a script and its localization files as one bundle: sibling `<name>.<LCID>.resx` files are pushed along with the script and wired into its dependency XML. A script that declares a localization resource without the RESX files is an error, not a warning.
- Additional dependencies with `--depends-on`; add the web resources to the profile's solution.

Changes while porting:

- **Folder deployment:** map a local folder to a name prefix (for example `dist/` to `cg_/`) and deploy all changed files in one run, publishing once at the end.
- An optional mapping file in the repository for projects whose layout does not follow the folder convention.
- Delete web resources that no longer exist locally only with an explicit `--prune`.

Commands: `dv webresource deploy|list|get|delete`.

## Phase 5: schema and data commands

Ported from the schema prototype, after deployment because deployment is what the replaced tools did:

- `dv table create|delete|metadata`, `dv column add <type>` for all column types, `dv choice create`, `dv record query|create|update`.
- The `dv init` setup wizard.

Changes while porting:

- Labels in any set of languages (by LCID) instead of a fixed English and German pair.
- Schema name rules (lower case, publisher prefix) enforced in `Core`, not only in the CLI.

## Phase 6: releases and documentation

- First preview release once phases 1 to 4 are done; schema and data commands follow in a later release.
- Pipeline guides with complete examples for Azure DevOps (federated service connection, `dotnet tool restore`) and GitHub Actions (OIDC).
- Self-contained single-file executables on GitHub Releases for machines without the .NET SDK.
- An agent skill (for Claude Code and similar tools) that describes the commands, adapted from the schema prototype's skill.

## Out of scope

- **Other services:** Azure DevOps, git credential handling, Entra ID and Microsoft Graph administration, SQL, Teams, SharePoint, Azure resources.
- **Power Platform administration:** environment lifecycle, DLP policies, capacity and licensing.
- **What `pac` and the Power Platform Build Tools already do well:** solution pack, unpack, import and export; canvas app packing. Pipelines use those tools alongside `dv`.
- **Agent-specific policies:** `dv` does not try to detect AI agents or apply separate permissions to them. What an agent can do is decided by the identity it signs in with.
- **Data pseudonymization and usage telemetry.**

## Open decisions

- **Plugin registration contract:** source-only attributes, a manifest file, or both (see phase 3).
- **App registration:** which tenant owns `dv`'s multi-tenant app registration, and getting it publisher-verified.
