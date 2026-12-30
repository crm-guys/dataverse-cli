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
- **Secure by default.** See [Authentication](#phase-2-authentication-done). No telemetry of any kind.
- **Generic.** No defaults specific to one company or project: no required base classes, publisher prefixes or label languages.
- **Small scope.** `dv` covers what existing tools do not cover well and composes with `pac` for the rest. See [Out of scope](#out-of-scope).

## Phase 0: skeleton (done)

- Repository, build configuration, solution with `Core` and `Cli` projects plus tests.
- `dv` packs and runs as a .NET tool (`CrmGuys.Dataverse.Cli`) targeting .NET 10.
- CI on Linux and Windows; tag-triggered release to nuget.org with trusted publishing.

## Phase 1: foundation (done)

Ported from the schema prototype:

- **Profiles:** named profiles holding environment URL, solution and publisher; a profile file in a folder that selects the profile for everything run below it; `dv profile list|create|use|delete` and `dv status`.
- **Web API client:** typed errors carrying Dataverse's error code and message; retry with backoff that honours `Retry-After`: on 429 for every request, on server errors, timeouts and network failures only for requests that are safe to repeat (GET, PUT, DELETE). Built on `Microsoft.Extensions.Http.Resilience`.
- **Global options:** `--profile` and `--json`.
- **Publishers and solutions:** `dv publisher list|create`, `dv solution list|create|select`, `dv solution version get|set|increment`.

Changes while porting:

- Move from `System.CommandLine` 2.0 beta 4 to the current release; the API changed substantially.
- Drop the separate contracts assembly. Interfaces live next to their implementations in `Core`.
- Drop the hand-rolled token cache. Until phase 2, sign-in is interactive only, with the client ID of the Dataverse SDK sample and Azure.Identity's encrypted token cache; phase 2 replaces it with its authentication layer.
- Unit tests for every ported service, against a fake `HttpMessageHandler`.

Also taken from the deployment prototype's HTTP gateway:

- **Server affinity across runs.** Dataverse pins a client to one server with affinity cookies, but each `dv` run is a new process. Without the cookies, consecutive runs can land on different servers, and a write from one run is not always visible to the next (a table created by one command missing for the column added by the next). `dv` keeps the cookies per profile and host and sends them on every call.
- Its throttling handling, where it improves on the schema prototype's client.

## Phase 2: authentication (done)

Rewritten, not ported. Three modes, chosen explicitly per profile, never guessed:

| Mode | For | Identity in the token | Client app |
|---|---|---|---|
| Interactive | People on a workstation | The signed-in Entra user, acting with their own Dataverse security roles | `dv`'s app registration by default |
| Broker | People on Windows, where Conditional Access requires a compliant device | The same | The same |
| Client secret | Pipelines | The customer's app registration, as a Dataverse application user | The same app registration |

Commands: `dv auth login|logout|status`.

### Interactive login

- Signs in through the system browser (MSAL, loopback redirect to `http://localhost`).
- **Client app.** Entra issues every token to an application, also when a person signs in. By default `dv` uses its own multi-tenant public client app registration, with the single delegated permission Dynamics CRM `user_impersonation`, so sign-ins appear as `dv` in customers' sign-in logs. A customer's admin approves it once per tenant; the approval covers every user and every environment in that tenant. Until that app registration exists (see [phase 4](#phase-4-first-release)), development signs in with `--client-id sdk-sample`.
- **Other apps.** `--client-id <guid>` signs in with another app registration, for example the customer's own. `--client-id sdk-sample` uses the client ID that Microsoft's Dataverse SDK falls back to when none is given (`51f81489-12ee-4a9e-aaae-a2591f45987d`), for tenants that have not approved `dv`'s app yet.
- The client ID is stored in the profile, so token refresh and later commands use the same app. Switching apps means signing in again.
- **Broker on Windows.** `--mode broker` signs in through the Windows sign-in broker (WAM) instead of the browser. The broker shows Entra the device, which Conditional Access policies requiring a compliant or domain-joined device need; the browser sign-in cannot. Windows keeps the tokens, bound to the device; MSAL's encrypted cache keeps only the account, in a cache of its own per profile. Explicit only: when a browser sign-in fails for the device (AADSTS53000, AADSTS53001), `dv` prints the broker login but does not switch on its own. The app registration needs the redirect URI `ms-appx-web://microsoft.aad.brokerplugin/<client-id>`.
- **Missing approval.** When Entra reports that the tenant has not approved `dv`'s app, `dv` stops. It never switches to another app on its own. It prints both ways out, every value filled in: the admin consent URL for that tenant (`https://login.microsoftonline.com/<tenant-id>/adminconsent?client_id=<dv-client-id>`), and the login command with `--client-id sdk-sample`.

### Client secret

- For pipelines, using the customer's app registration with a Dataverse application user. The client ID must be that app's own, so `sdk-sample` and other aliases are refused.
- The secret comes from the environment variable `DV_CLIENT_SECRET`, set from the pipeline's secret store. `dv` does not accept it as a command-line option, where it would end up in logs and process lists.
- A pipeline needs no profile: `DV_ENVIRONMENT_URL`, `DV_TENANT_ID`, `DV_CLIENT_ID` and `DV_CLIENT_SECRET` configure a run completely.

### Rules

- **Tokens** from interactive login are cached only in MSAL's encrypted persistent cache; with the broker, Windows keeps them. `dv` writes no token files of its own. Where the platform offers no encryption (Linux without a keyring), `dv` does not persist tokens unless the user explicitly opts in. Client secret runs keep tokens in memory only.
- **Secrets** are never written to disk by `dv`, and profiles never contain them.
- **Always an explicit client ID.** `Azure.Identity`'s interactive credential falls back to the Azure CLI's client ID when none is set; `dv` always sets one.
- **No MFA shortcuts.** `dv` does not store MFA seeds, generate one-time codes, or renew sign-ins to outlast the tenant's session policies.

## Phase 3: web resource deployment (deploy and init done)

Commands: `dv webresource deploy`, `dv webresource init`. Written anew after the example of spkl and XrmSync instead of ported from the deployment prototype.

- **Two sources.** `dv_sync.json` lists files with the properties of `spkl.json` (`uniquename`, `displayname`, `file`), so that a project moves over with the same names. Without it, a folder is deployed, and the path below the folder is the name. XrmSync always puts `<prefix>_<solution>/` in front, which fits no project that has other names already; `--name-prefix` does that on request.
- **Language files** hang below the script that uses them (`languagefiles`), or lie next to it in a folder. They become dependencies of the script in `dependencyxml`, which spkl and XrmSync leave to people. The maker portal writes a `libraryUniqueId` of its own there, not the ID of the web resource, so existing entries are found by name. `dv` only adds entries.
- `dv` does not search scripts for the names of RESX files: whoever writes the list knows them.
- **Unchanged files are added to the solution too.** spkl skips them, so a file that was in the environment before it was listed never gets into the solution.
- **`--prune` deletes, nothing else does.** A list often names only a part of what the solution holds.
- **Drafts:** content is compared with the published and the unpublished version. A draft that equals the file is only published, which completes a deployment whose publish failed.
- **One change set** creates web resources with IDs chosen by `dv`, links a script to language files created before it in the same set, and takes `MSCRM.SolutionUniqueName` on the create. The dependencies count at once for a new script; a changed `dependencyxml` counts only after publishing.
- Names may hold `_` and `-`, although the error of Dataverse names only letters, numbers, periods and slashes. A name needs something that looks like a publisher prefix, but no publisher has to have it.
- JSON has no web resource type. `dv` deploys listed `.json` files as scripts, as Microsoft's own are.

Still open:

- `dv webresource list|get|delete`.
- A watch mode that deploys files as they change.
- With `--prune`, Dataverse refuses to delete a language file that a script was linked to earlier. Removing the link and deleting the file cannot be one change set, because the link counts until the script is published.

## Form scripts (done)

Commands: `dv form add-library`, `add-handler`, `remove-library`, `remove-handler`. New, not ported.

- **Commands, not a list.** Registrations are not part of `dv_sync.json`, and `dv webresource deploy` does not touch forms.
- **Only `formLibraries` and `Handlers` change.** Handlers of Microsoft are under `InternalHandlers` of the same event. Parsing and writing the `formxml` of 73 forms of four system tables gave back the same text for each.
- **Events** are those the form editor offers for a form, a column and a tab. In the `formxml`, a tab event is inside its `tab`, the other three are below `form`.
- **Function and script identify a handler,** so the same function cannot be registered twice for one event with different parameters.
- **No protection against parallel changes.** Two commands that changed the same form at the same time both succeeded, and one change was lost. `If-Match` does not help: for a form, Dataverse compares it with the version of the published record, also when a draft exists, so a draft saved in between goes unnoticed. Two forms of one table changed at the same time failed once with a duplicate key (`0x80073002`) and worked when run again.
- **An unknown table** in a filter on `objecttypecode` fails with `0x80041102` instead of an empty result, so the table is read first.
- **The solution is left alone,** unlike with `dv column update`: the change is a draft of a form that is often in a solution already.

## Model-driven apps (views, forms and site maps done)

Commands: `dv app add-component`, `dv app sitemap show|create|add-area|add-group|add-subarea|move|set-title|remove`, `dv publish --app`. New, not ported.

- **Components belong to one version of an app.** `appmodulecomponent` refers to `appmoduleidunique`, not to `appmoduleid`, and also holds the components of old versions: 359 versions of 27 apps in one development environment. `dv` reads the app through `RetrieveUnpublishedMultiple` and takes the components of that version. `RetrieveUnpublishedMultiple` on `appmodulecomponent` itself fails with `0x80060888`.
- **What gets hidden is compared by type.** Microsoft documents that an app without selected forms or views of a table shows all of them, and does not mention types. But apps of Microsoft select only quick view forms or only quick create forms for some tables, which would leave these tables without a main form if types did not count.
- **Publishing validates the app.** An app without a site map fails with `0x80050114`, and the message does not name the cause; the function `ValidateApp` does. A view whose table is not in the app is only a warning there.
- **Dashboards** are forms with the table `none`.
- **A table goes into an app** through `AddAppComponents` with its own type and its metadata ID as the primary key, such as `Microsoft.Dynamics.CRM.contact` with `contactid`. The type `entity` adds the system table `entity` instead, without an error.
- **The draft of a site map can be incomplete.** `RetrieveUnpublished` does not support site maps (`0x80040800`). `RetrieveUnpublishedMultiple` does, but it evaluates `IsVisible`, a condition in site maps of Microsoft: it drops the entries that are hidden and the conditions themselves. Saving that XML would delete them for good. `dv` therefore reads the published XML when `componentstate` says that there is no draft, and refuses to change a draft of a site map with such conditions.
- **Dataverse checks little in a site map.** It refuses an empty one (`0x80090492`) and IDs with other characters than letters, digits and underscores, but saves unknown tables, missing web resources and duplicate IDs. `dv` checks these.
- **A site map cannot be deleted** while a published app uses it (`0x8004f01f`). One left without an app, such as after a failed run, is found by the unique name of the app and connected again.

Still open:

- Adding charts, and removing components.
- Icons, descriptions and privileges of site map entries.
- Naming the validation errors when `dv publish --app` fails.

## TypeScript declarations (done)

Commands: `dv typescript generate`, `dv typescript init`. A port of XrmDefinitelyTyped 6.6.1, which needs .NET Framework, Windows and a sign-in of its own.

- **Same folders, files and names**, so that a project moves over without changing its scripts. Compared with the declarations of an existing project, made with version 5.4.7: 645 of 647 enums were identical, the other two had new options, and the differences in forms were those of version 6.
- **A fixed language.** The Web API returns the name of a form in the language of the user, whatever the request asks for; `RetrieveLocLabels` returns all of them. Most custom labels exist in one language only, so the base language fills in.
- **Named tables only.** XrmDefinitelyTyped also adds every table that a public view refers to, so that changing a view changes the declarations. Tables of many-to-many relationships between generated tables and `activityparty` still come along, because XrmQuery needs them.
- **Active forms only.** An inactive form can have the same name as an active one and would take its type name.
- Left out: the old REST endpoint, versions before 9.2, declarations for views, and intersections of forms.
- About 180 tables with 460 forms take 40 seconds, with 8 requests at a time. Targets and options of columns can only be read by column type, which makes up to 7 requests per table.

The command also writes XrmQuery as JavaScript, fixed to Web API 9.2, into the folder `jslib` names. `dv` holds the file, so a project needs no other tool or package. An npm package with it was considered and left out: `dv` runs in these projects anyway, and most scripts are not bundled, so they cannot import a package. A base class for form scripts was left out as well: `dv` writes what XrmDefinitelyTyped writes.

Microsoft lists two differences between Web API 8.x and 9.x: names in the answers to FetchXML queries, and columns named like their table. The read queries of an existing project gave the same answers in 8.0 and 9.2.

## Phase 6: schema and data commands (done)

Ported from the schema prototype ahead of phase 3, so that the first release includes it:

- `dv table create|delete|metadata`, `dv column add <type>` for all column types, `dv choice create`, `dv record query|create|update`.
- The `dv init` setup wizard.

Changes while porting:

- Labels in any set of languages (by LCID) instead of a fixed English and German pair. A label option takes every language in one value (`Project|1031=Projekt`); the first part is in the command's `--language`, else the profile's language (profile file format 3), else the environment's base language.
- Schema name rules (lower case, publisher prefix) enforced in `Core`, not only in the CLI.
- No project defaults: the prefix and option value prefix come from the solution's publisher, and labels that the prototype filled in English (yes/no options, the primary name column) are required options.
- Create commands are idempotent: an existing table, column or choice is left unchanged and only added to the solution; a name taken by a different kind of component is a `conflict` error.
- Every `dv init` step works from options; prompts appear only on a terminal.
- Fixes: choice values start at the publisher's option value prefix, lookups reference the target's primary key, customer columns use `CreateCustomerRelationships`, relationship names include the table, date columns store dates without time zone conversion.

## Agent skill (done)

Adapted from the schema prototype's skill: a Claude Code plugin, `dataverse`, served from this repository as a plugin marketplace (`plugins/dataverse`).

- The first way to install `dv`: the skill installs it, keeps a global install on the latest release, and uses the version a project pins in its tool manifest as it is.
- Carries the order of work, conventions and traps; `dv <command> --help` stays the authority on syntax, so the skill cannot drift from the commands.
- Generic: no company feed, prefix or ticket system. Bugs are drafted as GitHub issues with customer data replaced by placeholders.
- Without a version field, so every commit to `main` is a new version for marketplaces with auto-update on.

## Solution components and publishing (done)

New, not ported:

- `dv solution add-component` adds an existing form, view, web resource, table or column to an unmanaged solution without changing it. Tables go in as a shell (no subcomponents, no table metadata), and a form, view or column brings its table as a shell, so an export contains only what was added. For a column, `AddSolutionComponent` adds the table as a shell on its own and brings a custom lookup's relationship even with `DoNotIncludeSubcomponents`; a system lookup such as `ownerid` comes without one. `dv` still adds the table first, so that the result can say whether it was added.
- `dv publish` publishes tables, global choices and web resources in one `PublishXml` request, or everything with `--all` as a system job (`PublishAllXmlAsync`), because a synchronous `PublishAllXml` can outlast the connection. While another customization runs in the environment, it waits and tries again for about 10 minutes. Dataverse reports that case as status 429 with `SolutionConcurrencyFailure` (`0x80071151`), not with the `CustomizationLockEx` codes.
- `dv column add` follows the same rule: before it creates a column, it adds the column's table and every table a lookup, customer or polymorphic column refers to as a shell, unless the solution holds them already. A create request with the `MSCRM.SolutionUniqueName` header adds a missing table with behavior `withoutSubcomponents`, table properties included; a table that is in the solution as a shell first stays a shell, also with `CreateCustomerRelationships`, which takes the solution as a parameter.

## Unpublished drafts (done)

New, not ported:

- `dv publish` lists the drafts of forms, views, charts and web resources that go live, and `--dry-run` lists them without publishing. Dataverse marks no draft, so each table's records are read twice with the same filter, normally and through `RetrieveUnpublishedMultiple`, and their content columns compared. The published read returns `formxml` with labels in the caller's language only, while the unpublished read has every language; both are reduced to the published languages before comparing, so a draft that changes only labels in other languages is missed. Drafts of columns, table properties and the ribbon are visible only through `RetrieveAsIfPublished` on the metadata and are not covered.
- `dv record update` on a form, view, chart or web resource compares its draft with the published version through `RetrieveUnpublished` first and fails with `unpublishedChanges` when they differ, unless `--overwrite-draft` is given. `dv record query --unpublished` reads drafts.

## Solution contents (done)

New, not ported:

- `dv solution list-components` lists the components of a solution with type names, names and, for tables, their behavior (`rootcomponentbehavior` as `all`, `withoutSubcomponents` or `shell`), the parts of a table or app nested below it through `rootsolutioncomponentid`. It reads `solutioncomponent`, which is complete, and not the virtual table `msdyn_solutioncomponentsummaries` of the maker portal: on a solution with 26 components, that returned 9 rows without a filter and none of the forms, views or app settings.
- Types with a fixed number are mapped in code. Type 80 (model-driven app) is not even in the `componenttype` choice, and `solutioncomponentdefinition` holds only 18 types below 10000, none of them the common ones. The others, whose numbers differ between environments, come from `solutioncomponentdefinition` and are named after their table (`primaryentityname`).
- Names come from the definitions of tables, columns, keys, relationships and global choices, and from the records for everything else, through the table's primary name column or a fixed alternative where that is empty (app settings are named by their setting definition). Global choice definitions refuse `$filter`, so each is read on its own. Records are read with `Microsoft.Dynamics.CRM.In`, not `or`: `sitemaps` answers an `or` filter on its ID with only one of the site maps, and an unfiltered query with a single site map.

## Solution search (done)

New, not ported:

- `dv solution list --name` and `--publisher` filter on the server, combined with AND. Dataverse runs `contains` as SQL LIKE, so `_`, `%` and `[` are wildcards there: in a development environment with 275 unmanaged solutions, `contains(uniquename,'_') or contains(friendlyname,'_')` returned all 275, the same filter with `[_]` the 165 that hold an underscore. dv puts these characters in brackets and refuses `*` and `?`, which stay free for a pattern syntax.
- An empty result with `--publisher` triggers one lookup of the publisher, so a mistyped name fails instead of looking like a publisher without solutions.

## Labels in every language (done)

New, not ported:

- `dv table metadata` keeps `displayName`, `pluralName` and `description` as text in the caller's language. `--all-languages` adds `displayNames`, `pluralNames` and `descriptions` with every language by LCID, read from `LocalizedLabels` in the same request; without it they are left out. The switch only adds fields and never changes a field's type. Always adding them tripled the `--json` of account in an environment with 7 languages (113 KB to 370 KB for 337 columns); without the switch it is 168 KB, the rest of the growth being the column descriptions and flags.
- Columns add `isManaged`, `isCustomizable` and `isRenameable` (the `Value` of the managed properties), which explain why a label cannot be changed.
- `--column` reads only the named columns through `$filter` inside `$expand=Attributes(...)`, which the metadata endpoint accepts. A name the table does not have is an error.
- A column label changed with a metadata `PUT` and `MSCRM.MergeLabels: true` shows in `EntityDefinitions` before publishing. `RetrieveEntity` returned the same texts with `RetrieveAsIfPublished` false and true.
- Not done: every raw property of `EntityDefinitions` (`--properties all`), for comparing environments. That passes the Web API's answer through and fits a generic read-only command such as `dv api get <path>` better, which is still open.

## Column labels (done)

New, not ported:

- `dv column update` changes the display name or description of an existing column in the languages given, with a `PUT` of the whole column definition and `MSCRM.MergeLabels: true`, then adds the column to the solution with `AddSolutionComponent`, its table as a shell. The `PUT` carries no `MSCRM.SolutionUniqueName`, which puts a table that is not in the solution yet in with its properties.
- Despite `MSCRM.MergeLabels`, Dataverse overwrites the text of the base language with the one sent when a label leaves the base language out: changing only 1033 in an environment with base language 1031 set both to the English text, and the same happened with 1040. With every current text sent and only the changed ones replaced, the other languages kept theirs, in any order. In that test the base language was also the caller's language, so it may be the caller's language that gets overwritten.
- Dataverse answers 204 also when it keeps a label: for the logical columns `owningteam` and `owninguser` (`IsLogical` true), on a system table and on a custom one, although both have `IsRenameable` true; `owningbusinessunit`, `ownerid` and `createdon` changed. `dv` reads the column back and fails with `notApplied`.
- A label that has the text already is not sent, so a second run changes nothing.

## Read-only profiles (done)

- `dv profile set --read-only true` makes every command that changes the environment fail before its first request. The Web API client refuses everything but GET for such a profile as well, so a new command that forgets the check still changes nothing.
- The setting is optional: a profile without it allows changes, and `dv` writes it only while it is on. The profile file then has format 4, otherwise it stays at format 3. An older `dv` would ignore the setting and drop it with its next write, so it has to refuse the file.

## Early releases

`0.1.1`, with phases 1, 2 and 6 and plugin deployment, released before phase 4 so that people can use `dv` early. The `0.1.0-alpha` versions came before it; `0.1.0` was tagged but never published. Commands, options and `--json` output may change in any release before 1.0.

What it does not have yet, and what phase 4 still requires:

- `dv`'s own app registration: interactive sign-in needs `--client-id`, for example `--client-id sdk-sample`. Because there is no default client ID yet, adding one later makes no tenant approve again.
- The rest of phase 4's list: integration tests, real use in a pipeline, security review, guides and a package icon.

## Phase 4: first complete release

Phases 1 to 3.

- **Compatibility contract:** command names, options, the shape of `--json` output and exit codes. Releases before 1.0 may still change them, and the release notes call out every change. From 1.0, changes follow semantic versioning.
- **Own app registration:** create a dedicated `crm-guys` Entra tenant, register `dv`'s multi-tenant app there (public client, redirect URIs `http://localhost` and `ms-appx-web://microsoft.aad.brokerplugin/<client-id>` for the broker, delegated Dynamics CRM `user_impersonation`, no secret, at least two owners), and make its client ID the default. The tenant must exist before the release: an app cannot move to another tenant later, and a new client ID would make every customer approve again.
- **Approval flow tested from a second tenant:** sign in against a Dataverse environment in a tenant other than the app's own, to check the missing-approval error, the admin consent URL and `--client-id sdk-sample` as a customer sees them.
- **Integration tests:** a Dataverse environment owned by the project, never a customer's, with fixtures such as a sample web resource folder. A CI job runs the tests against it on `main` and before each release, not for pull requests from forks.
- **Real use first:** replace an existing web resource deployment (spkl or Daxif) in one real project's pipeline, in both Azure DevOps and GitHub Actions, installing `dv` with `dotnet tool restore`.
- **Security review** of all ported code: token and secret handling, and no customer names or URLs in code, tests or history.
- **Documentation:** README with usage and an authentication overview, without the early-development notice; pipeline guides for Azure DevOps and GitHub Actions; a guide for customer admins on approving `dv`'s app; release notes on GitHub Releases.
- **Repository:** a package icon.
- **Publish:** push the tag, approve the run in the `release` environment, check the package page on nuget.org, then install from nuget.org in a real pipeline.

## Phase 5: plugin deployment (done, except packages and trace logs)

Built ahead of phase 3, after the example of XrmSync and Daxif instead of the deployment prototype. Commands: `dv plugin deploy`, `dv plugin list`.

- **Registration contract:** the formats of Daxif and XrmPluginCore, because XrmMockup reads them too: unit tests and deployments share one declaration. Attributes or a manifest file would stay invisible to XrmMockup until its metadata is generated again after a deployment.
- **dv runs customer code.** Both formats declare steps in constructors, so `MetadataLoadContext` cannot read them. `dv` creates the plugin classes, in a load context of their own, and never calls `Execute`. The contracts are found by name, so `dv` ships no XrmPluginCore assembly.
- **`--mode sync` deletes by default,** as Daxif does; `add` and `delete` do one half each. There is no `--prune`.
- **One transaction.** A `$batch` change set covers plugin assemblies: when a later write failed, the uploaded assembly, the deleted types and the new steps were all rolled back. The error names the failed write by `Content-ID`.
- Dataverse refuses an assembly that lacks a registered class (`0x8004418b`), so deletions come before the upload and new types after it.
- An update of `sdkmessageprocessingstepimage` without its step fails with "An unexpected error occurred" (`0x80040216`), and so does a `PATCH` of `pluginassembly` with the `MSCRM.SolutionUniqueName` header; the assembly goes into the solution with `AddSolutionComponent`. For steps, custom APIs and their parameters, a `PATCH` with the header adds them to the solution.
- Whether the assembly changed is decided by comparing `content`. `sourcehash` is empty unless the deploying tool writes it, and stays old when another tool updates the assembly; `dv` writes it for Daxif and XrmSync.
- A custom API gets a step in stage 30 for its implementation, which cannot be deleted on its own; `dv` leaves stage 30 out.

The NuGet package `CrmGuys.Dataverse.Plugins` has a base class for plugins, one for custom APIs and the registration enums, for projects that would otherwise copy them. It is built and released with `dv`, in the same version.

- `dv` does not depend on it and reads it like any other class in Daxif's format. That format needs no shared assembly, so the package has no dependency but the Dataverse SDK, and one DLL to merge.
- The names are those of Daxif's base class, so that projects with a copy of it change little more than their `using` lines.
- No dependency injection, which would bring four more DLLs to merge. XrmPluginCore has it.
- Daxif's format has no field for deleting the job of an asynchronous step after success, so the package has no setting for it.

Still open:

- **Plugin packages:** assemblies with dependencies. `dv` refuses to update an assembly that belongs to a package.
- Reading plugin trace logs (`dv plugin trace`).

## Later

- **More sign-in options:** workload identity federation for GitHub Actions (no secret to rotate; Azure DevOps service connections work already), certificates, managed identity, and device code for sessions without a browser.
- **Publisher verification** of `dv`'s app registration, which removes the "unverified" label from the approval prompt.
- Self-contained single-file executables on GitHub Releases for machines without the .NET SDK.

## Out of scope

- **Other services:** Azure DevOps, git credential handling, Entra ID and Microsoft Graph administration, SQL, Teams, SharePoint, Azure resources.
- **Power Platform administration:** environment lifecycle, DLP policies, capacity and licensing.
- **What `pac` and the Power Platform Build Tools already do well:** solution pack, unpack, import and export; canvas app packing. Pipelines use those tools alongside `dv`.
- **Agent-specific policies:** `dv` does not try to detect AI agents or apply separate permissions to them. What an agent can do is decided by the identity it signs in with.
- **Data pseudonymization and usage telemetry.**
