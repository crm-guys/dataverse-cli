# dataverse-cli

`dv` is a command-line tool for Microsoft Dataverse. It works with solutions, tables, columns, choices, plugins, web resources, form scripts, model-driven apps and records, and generates TypeScript declarations, from a developer workstation or a CI/CD pipeline.

> **Status:** early version, before 1.0. Profiles, sign-in, publishers, solutions, tables, columns, choices, plugins, web resources, form scripts, views, forms and site maps of model-driven apps, TypeScript declarations, records and publishing work. Commands, options and `--json` output may still change in any release until 1.0. `dv` has no app registration of its own yet, so interactive sign-in needs `--client-id` (see [Authentication](#authentication)). See the [roadmap](https://github.com/crm-guys/dataverse-cli/blob/main/docs/roadmap.md) for what is planned.

## Install

### With Claude Code

The `dataverse` plugin for [Claude Code](https://code.claude.com/docs) teaches Claude to work with `dv`, and Claude installs `dv` itself the first time you ask for Dataverse work. All you need is the .NET 10 SDK. This repository is the plugin's marketplace.

Add this to your Claude Code settings, `~/.claude/settings.json`:

```json
{
  "extraKnownMarketplaces": {
    "dataverse-cli": {
      "source": { "source": "github", "repo": "crm-guys/dataverse-cli" },
      "autoUpdate": true
    }
  },
  "enabledPlugins": {
    "dataverse@dataverse-cli": true
  }
}
```

Claude Code downloads the plugin in the background during your next session; if `/dataverse:dataverse` is not there yet, run `/reload-plugins` or start a new session. Every commit to `main` is a new version of the plugin, and with `autoUpdate` Claude Code fetches it during a session; it takes effect in the next session, or after `/reload-plugins`. Claude updates a global install of `dv` to the latest release when it first uses it in a session. A version pinned in a project's tool manifest stays as the project pinned it.

To install everyone in an organization, put the same JSON in the organization's managed settings: on claude.ai under Organization settings → Claude Code → Managed settings, or in a `managed-settings.json` file. Managed settings also keep auto-update from being turned off.

Installing from within Claude Code works too, but leaves auto-update off, which Claude Code does for every marketplace outside Anthropic's own:

```text
/plugin install dataverse --marketplace crm-guys/dataverse-cli
```

Then turn on auto-update under `/plugin` → Marketplaces → `dataverse-cli`; otherwise the plugin stays at the version you installed. Claude Code before 2.1.275 takes two commands: `/plugin marketplace add crm-guys/dataverse-cli`, then `/plugin install dataverse@dataverse-cli`.

Claude uses the skill whenever you ask for Dataverse work, in every project; `/dataverse:dataverse` invokes it directly. It checks the profile and sign-in first, builds schema names from the publisher's prefix, stays out of the default publisher and solution, and shows every change before it runs. It marks profiles for production as read-only and allows changes there only after you agree.

### Manually

`dv` is distributed as a .NET tool on nuget.org (package `CrmGuys.Dataverse.Cli`). Installing it needs the .NET SDK; running it needs the .NET 10 runtime or later.

In a project or pipeline, pin the version in a local tool manifest so every run uses the same build:

```powershell
dotnet new tool-manifest
dotnet tool install CrmGuys.Dataverse.Cli --version 0.2.0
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

### Setup

`dv init` sets up a profile in one go: environment, sign-in, publisher and solution. On a terminal it asks for whatever the options leave out; in a script, give every value as an option:

```powershell
dv init                                  # asks for everything
dv init dev --environment https://contoso.crm4.dynamics.com --client-id sdk-sample `
  --publisher contoso --publisher-display-name "Contoso" --publisher-prefix cts `
  --solution contoso_core --solution-display-name "Contoso Core" --local
```

An existing solution brings its publisher, so `--solution contoso_core` alone is enough when the solution exists. A publisher or solution that does not exist is created from `--publisher-display-name` and `--publisher-prefix`, or `--solution-display-name`. Running `dv init` again with the same values changes nothing. It also takes `--language` and the sign-in options of `dv auth login` (`--client-id`, `--tenant`, `--mode`, `--allow-unencrypted-token-cache`); a profile that is signed in already is not signed in again unless one of them is given. `--default` makes the profile the default, `--local` writes a `.dvprofile` file for the current folder.

### Profiles

A profile names an environment and, optionally, the publisher and solution that later commands use by default. Profiles never contain secrets or tokens.

```powershell
dv profile create dev --environment https://contoso.crm4.dynamics.com
dv profile list
dv profile use dev --global     # make it the default profile
dv profile use dev --local      # select it for this folder and everything below
dv profile delete dev           # deletes its token cache too
dv profile set --language 1031  # write labels without a language code in German; 'base' for the environment's base language
dv profile set --read-only true # refuse every command that changes the environment
dv status                       # the profile in use, where it was selected, its environment, publisher, solution and language
```

The first profile you create becomes the default; pass `--default` to make a later one the default. `dv profile use --local` writes a `.dvprofile` file containing the profile name. Commit it to a repository to select the right profile for everyone working in it.

Every command picks its profile from the first of these that names one:

1. the `--profile <name>` option,
2. the `DV_PROFILE` environment variable,
3. the nearest `.dvprofile` file, looking in the current folder and then in each parent folder,
4. the default profile.

A profile named by one of these that does not exist is an error; `dv` does not fall back to the next one. When `DV_ENVIRONMENT_URL` is set, the run uses no profile at all (see [Pipelines](#pipelines)).

A read-only profile keeps you from changing the wrong environment by accident, for example when a production profile is still selected. Every command that changes the environment then fails with kind `readOnlyProfile` before it sends anything, and names the profile and the environment. Reading and `--dry-run` still work, and so does `dv init` as long as it has no publisher or solution to create. `dv profile set --read-only false` allows changes again. This protects against mistakes only: the profile can be changed back, and runs configured by `DV_ENVIRONMENT_URL` do not use a profile. Real protection is the user's security role in Dataverse.

### Authentication

Every profile signs in one of the first three ways, recorded in the profile by `dv auth login`. The fourth is for Azure DevOps pipelines and needs no profile (see [Pipelines](#pipelines)). `dv` never picks the mode on its own.

| Mode | For | Who acts in Dataverse | Tokens |
|---|---|---|---|
| Interactive | People on a workstation | You, with your own security roles | MSAL's encrypted token cache, one per profile |
| Broker | People on Windows, where the tenant requires a compliant device | You, with your own security roles | Kept by Windows, bound to the device; MSAL's encrypted cache keeps only the account |
| Client secret | Pipelines | An app registration, as a Dataverse application user | Memory only |
| Service connection | Azure DevOps pipelines, without a secret | The app registration of the service connection, as a Dataverse application user | Memory only |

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

**Broker sign-in** (`--mode broker`, Windows only) signs you in through the Windows sign-in broker (WAM) instead of the browser, as `pac` does. The broker shows Entra which device you sign in from, so it gets past Conditional Access policies that require a compliant or domain-joined device. A browser sign-in fails there with AADSTS53000 or AADSTS53001, and when the error reaches `dv`, it prints the broker login.

```powershell
dv auth login --mode broker --client-id <app-client-id>
```

The app registration needs the redirect URI `ms-appx-web://microsoft.aad.brokerplugin/<client-id>` under *Mobile and desktop applications*; `sdk-sample` has it. Without it, Entra refuses with AADSTS50011 and `dv` names the URI to add. Windows keeps the tokens, bound to the device; the profile's encrypted cache keeps only the account, so `--allow-unencrypted-token-cache` does not apply. `dv auth logout` signs the account out of the app in Windows, but your Windows sign-in stays, so the next login may not ask for a password. The broker needs a signed-in Windows session: pipelines sign in with a client secret or a service connection.

**Client secret sign-in** uses your own app registration, set up as an application user in the environment. `dv` reads the secret only from the environment variable `DV_CLIENT_SECRET` and never stores it; there is no command-line option for it, because command lines end up in logs. `sdk-sample` is refused: a client secret belongs to your app.

```powershell
$env:DV_CLIENT_SECRET = "<secret from your secret store>"
dv auth login --mode client-secret --client-id <app-client-id>
```

### Pipelines

A pipeline needs no profile. These environment variables configure a run completely:

| Variable | Value |
|---|---|
| `DV_ENVIRONMENT_URL` | The environment URL, for example `https://contoso.crm4.dynamics.com` |
| `DV_TENANT_ID` | The tenant ID of the environment |
| `DV_CLIENT_ID` | The client ID of your app registration |
| `DV_CLIENT_SECRET` | Its client secret, from the pipeline's secret store |
| `DV_SERVICE_CONNECTION_ID` | In Azure DevOps, instead of `DV_CLIENT_SECRET`: the ID of a service connection |

Commands that create tables, columns or choices need `--solution` in such a run, because there is no profile to take the solution from.

`DV_ENVIRONMENT_URL` switches the run to these variables. It wins over a `.dvprofile` file and the default profile, so a `.dvprofile` committed for developers does not get in the pipeline's way. Selecting a profile with `--profile` or `DV_PROFILE` as well is an error. When a variable is missing or invalid, every command fails with exit code 2 and names it. Check the configuration with `dv auth status`, which gets a token without changing anything.

#### Azure DevOps without a secret

With a service connection that uses workload identity federation, there is no secret to store. Azure DevOps issues a short-lived token for the run, and Entra exchanges it for an access token of the app registration:

```yaml
- script: dotnet dv plugin deploy MyPlugins.dll --solution MySolution
  env:
    DV_ENVIRONMENT_URL: https://contoso.crm4.dynamics.com
    DV_TENANT_ID: <tenant ID>
    DV_CLIENT_ID: <client ID of the service connection's app registration>
    DV_SERVICE_CONNECTION_ID: <ID of the service connection>
    SYSTEM_ACCESSTOKEN: $(System.AccessToken)

# Azure DevOps issues the token only if a task in the same stage names the service connection
- task: PowerPlatformToolInstaller@2
- task: PowerPlatformWhoAmi@2
  inputs:
    authenticationType: PowerPlatformSPN
    PowerPlatformSPN: <name of the service connection>
```

- `DV_SERVICE_CONNECTION_ID` is the ID, not the name: the `resourceId` in the address of the service connection's page in the project settings.
- `SYSTEM_ACCESSTOKEN` has to be mapped as shown, because Azure DevOps does not pass it to scripts by itself. It sets `SYSTEM_OIDCREQUESTURI`, the address `dv` requests the token from, on its own.
- A task in the same stage has to reference the service connection by name; the ID in `DV_SERVICE_CONNECTION_ID` is not enough. The task may come after `dv`. Any task that takes the service connection will do; if the pipeline has one already, the two tasks above are not needed. Without the reference, Azure DevOps answers HTTP 400, "There is no explicit reference to service connection".
- The pipeline needs permission to use the service connection: *Security > Pipeline permissions* on the service connection.
- The app registration must be an application user in the environment, as with a client secret.

Setting both `DV_CLIENT_SECRET` and `DV_SERVICE_CONNECTION_ID` is an error. When signing in fails, the message says whether Azure DevOps refused the token (wrong ID, missing permission or missing reference) or Entra did (no matching federated credential).

### Publishers and solutions

```powershell
dv publisher list
dv publisher create --unique-name contoso --display-name "Contoso" --prefix cts

dv solution list                       # unmanaged solutions; add --include-managed for all
dv solution list --name core --publisher contoso --json
dv solution create --unique-name contoso_core --display-name "Contoso Core" --publisher contoso
dv solution select contoso_core        # store the solution and its publisher in the profile
```

`dv publisher create` derives the option value prefix from the customization prefix unless you pass `--option-value-prefix`, so the same prefix always gives the same value. `dv solution create` uses the profile's publisher when `--publisher` is not given.

`dv solution list --name` finds solutions whose unique name or display name contains the text, case-insensitive. The text is matched as written: `_` and `%` are no wildcards, and `*` or `?` are refused. `--publisher` takes the publisher's unique name, and an unknown one is an error. No match gives an empty list and exit code 0. For other conditions, query the table with `dv record query --table solution --filter ...`.

### Solution versions

```powershell
dv solution version get
dv solution version set 1.2.0.0
dv solution version increment build    # major, minor, build or revision; later parts reset to 0
```

The version commands work on the profile's solution; pass `--solution <unique-name>` for another one.

### Components of a solution

```powershell
dv solution list-components                             # the profile's solution
dv solution list-components --solution contoso_core --json
dv solution list-components --type form                 # only forms, each with its table
```

`dv solution list-components` lists what a solution holds, managed or unmanaged: each component's type, name and ID. Forms, views, columns and the other parts of a table are nested below the table, the settings of a model-driven app below the app. A table's `behavior` says what it brings into an export: `all` (its properties and every part), `withoutSubcomponents` (its properties and the parts listed below it) or `shell` (only the parts listed below it). Importing a table with its properties overwrites the target's table properties; a shell leaves them alone.

`--type` lists one type as a flat list, each component with the `parent` it belongs to. It takes the type names the list shows, such as `table`, `column`, `form`, `view`, `webResource`, `modelDrivenApp` or `appsetting`, or a component type number. Types numbered above 10000 differ between environments and are named after the table that holds them. A component without a name, or in a table the signed-in user may not read, is listed with its type number and ID.

### Existing components

```powershell
dv solution add-component --form <form-id>              # its table comes along as a shell
dv solution add-component --view <view-id>              # a system view; its table comes along as a shell
dv solution add-component --web-resource cts_/main.js
dv solution add-component --table account               # the table as a shell
dv solution add-component --table account --column createdon   # the column; its table comes along as a shell
```

`dv solution add-component` adds a component that exists already to an unmanaged solution without changing it; a managed solution is refused. It takes one of `--form`, `--view`, `--web-resource` or `--table`, or `--table` with `--column` for a column of that table, and works on the profile's solution unless `--solution` names another. A table goes in as a shell, without its columns, forms, views or properties, so that an export of the solution contains only what was added. A form, view or column brings its table as a shell when the solution does not hold the table yet. A custom lookup column brings its relationship, which Dataverse adds on its own; a system lookup such as `ownerid` comes alone. `--include-required` also adds the components Dataverse lists as required, such as the web resources a form uses.

A component the solution holds already, on its own or through its table with all its parts, is left as it is. The result says what happened (`addedToSolution`, `tableAddedToSolution`). Find the ID of a form with `dv record query --table systemform --select formid,name --filter "objecttypecode eq 'account'"`, and of a view with `--table savedquery`.

### Publishing

```powershell
dv publish --table account --dry-run          # list the drafts that would go live, publish nothing
dv publish --table account                    # repeat --table, --choice, --web-resource and --app as needed
dv publish --web-resource cts_/main.js --choice cts_priority
dv publish --app cts_sales                    # a model-driven app, by its unique name
dv publish --all                              # all customizations, as a system job that dv waits for
```

Changes to forms, views, labels and web resources reach users only once they are published, and a solution export contains only published customizations. Forms, views, columns and ribbon changes are published through their table: `dv publish --table account` publishes every unpublished change to account, including those of other people. A model-driven app is published on its own with `--app`; that takes every unpublished change to the app and its site map live, but not the drafts of its forms and views. Dataverse validates the app first and refuses to publish one with errors, such as one without a site map (`0x80050114`). `dv publish` checks that every table, choice, web resource and app exists, then publishes them in one request.

Before it publishes, `dv publish` lists the drafts that go live: forms, views and charts of each table, and each web resource, whose unpublished version differs from the published one. `--dry-run` stops there. With `--json`, the list is `drafts`, each with `kind` (`form`, `view`, `chart` or `webResource`), `id`, `name`, `table` and the `changed` columns (`formxml`; `fetchxml` and `layoutxml`; `datadescription` and `presentationdescription`; `content`). The list leaves out drafts of columns, table properties, the ribbon, choices and apps; `draftsCover` names the kinds it covers. Dataverse returns a published form with its labels in your language only, so a draft that changes labels in other languages alone is not listed. `--all` can take several minutes in a large environment, longer than a request stays open, so it runs as a system job and `dv` checks every 5 seconds whether the job is done. Dataverse runs one customization at a time. While another one runs, such as a solution import or someone else's publish, `dv publish` waits and tries again for about 10 minutes before it gives up.

### Plugins

```powershell
dv plugin deploy bin/Release/net462/Contoso.Plugins.dll --dry-run     # show the changes, make none
dv plugin deploy bin/Release/net462/Contoso.Plugins.dll --solution contoso_core
dv plugin deploy bin/Release/net462/Contoso.Plugins.dll --mode add    # delete nothing
dv plugin list --assembly Contoso.Plugins
```

`dv plugin deploy` registers an assembly with the steps, images and custom APIs that its classes declare in code. It reads the formats of [Daxif](https://github.com/delegateas/Daxif) (`PluginProcessingStepConfigs`, `GetCustomAPIConfig`) and [XrmPluginCore](https://github.com/delegateas/XrmPluginCore). [XrmMockup](https://github.com/delegateas/XrmMockup) reads the same ones, so unit tests run the steps that `dv` deploys, and the plugin project needs no change.

A new project gets a base class for plugins and custom APIs, and the enums for the registration, from the NuGet package [CrmGuys.Dataverse.Plugins](https://github.com/crm-guys/dataverse-cli/blob/main/src/CrmGuys.Dataverse.Plugins/README.md). Its README shows how to start a plugin project and how to merge the package into the plugin DLL, which Dataverse needs. The package is optional: every base class in one of the formats above works.

These declarations exist only in code. To read them, `dv` loads the assembly and creates an instance of each plugin class that has them, with your permissions; it never calls `Execute`. Deploy only assemblies you trust. The dependencies of the assembly must be in its folder, as a build leaves them. The Dataverse SDK (`Microsoft.Xrm.Sdk.dll`, `Microsoft.Crm.Sdk.Proxy.dll`) can be missing there, for example after ILMerge or with `<Private>False</Private>`: `dv` then uses the copy it comes with.

| `--mode` | Creates and changes | Deletes what the assembly no longer declares |
|---|---|---|
| `sync` (default) | yes | yes |
| `add` | yes | no |
| `delete` | no | yes; the assembly is not uploaded |

- **One transaction.** `dv` first checks every step, message, table and user, then sends all writes as one change set. When one fails, Dataverse undoes all of them. Only a deployment with more than 1,000 writes is split, and `dv` says so.
- **What identifies a step:** its class, message, table, stage and mode (synchronous or not). Changing one of them deletes the step and creates another; with `--mode add` the old one stays and both run.
- **Recreated:** Dataverse does not allow every property of a custom API to change, for example its binding. `dv` then deletes the API and creates it again, in every mode but `delete`.
- **Left alone:** steps and custom APIs that are managed, are not in the solution, or belong to a class that declares nothing in these formats, such as steps registered by hand. The result lists them under `kept`. When their class is gone from the assembly, the deployment fails before it changes anything, because Dataverse would refuse the assembly.
- **Not supported yet:** plugin packages (assemblies with dependencies). An assembly that needs others has to be merged with them.

`dv plugin` is based on the ideas of [XrmSync](https://github.com/context-and-oss/XrmSync) and Daxif; see [THIRD-PARTY-NOTICES.md](https://github.com/crm-guys/dataverse-cli/blob/main/THIRD-PARTY-NOTICES.md).

### Web resources

```powershell
dv webresource init                                          # create dv_sync.json with an example entry
dv webresource init dist                                     # create it with the files of a folder
dv webresource deploy --dry-run                              # show the changes, make none
dv webresource deploy                                        # deploy the files in dv_sync.json
dv webresource deploy dist --solution contoso_core           # deploy every web resource of a folder, without dv_sync.json
```

`dv webresource deploy` uploads the files whose content differs from the environment, adds all of them to the solution and publishes what changed. It takes them from one of two places.

**A list.** `dv_sync.json` names each file:

```json
{
  "solution": "contoso_core",
  "webresources": {
    "files": [
      {
        "uniquename": "cts_/scripts/account.js",
        "displayname": "Account form",
        "file": "dist/cts_/scripts/account.js",
        "languagefiles": [
          {
            "uniquename": "cts_/strings/account.1031.resx",
            "file": "dist/cts_/strings/account.1031.resx"
          },
          {
            "uniquename": "cts_/strings/account.1033.resx",
            "file": "dist/cts_/strings/account.1033.resx"
          }
        ]
      },
      {
        "uniquename": "cts_/images/logo.svg",
        "file": "dist/cts_/images/logo.svg"
      }
    ]
  }
}
```

| Property | Meaning |
|---|---|
| `uniquename` | The name of the web resource. Required |
| `file` | The local file, relative to `dv_sync.json`. Required |
| `displayname` | Without it, a new web resource gets its unique name, and an existing one keeps the display name it has |
| `languagefiles` | The RESX files a script takes its strings from. Several scripts can list the same one |
| `language` | The language code of a language file. Without it, the number in the name counts, such as `.1031.resx` |

`solution` is optional; `--solution` wins over it, and without both the profile's solution is used. Comments are allowed.

**A folder.** Every web resource below the folder is deployed, and its path below the folder is its name: `dist/cts_/scripts/account.js` becomes `cts_/scripts/account.js`. For a folder without a `cts_` folder in it, `--name-prefix cts_/` puts the prefix in front. `account.1031.resx` next to `account.js` is a language file of that script. `.json` files are left out, because build tools write their own; list them in `dv_sync.json` to deploy them.

- **Language files** are set as dependencies of the script. Without that, `Xrm.Utility.getResourceString` does not find the strings at run time. It looks for the language by the number in the name, so keep the number there. Dependencies that a script has already stay.
- **Checked first.** A missing file, an unknown extension or a wrong entry stops the deployment before the first write, and the message lists all of them. So do new names with characters that Dataverse refuses, such as spaces and umlauts.
- **One transaction.** All writes are sent as one change set, and Dataverse undoes all of them when one fails. Only a deployment with more than 1,000 writes or 64 MB of content is split, and `dv` says so.
- **Drafts.** When the content of a web resource has unpublished changes that differ from the file, the deployment fails with kind `unpublishedChanges` before it changes anything. `--overwrite-draft` replaces them.
- **Deleting.** Web resources that are in the solution but not among the files stay and are listed under `kept`. `--prune` deletes the unmanaged ones, from the environment and not only from the solution. Dataverse refuses to delete one that is still in use, for example a language file that a script is linked to.
- **Managed** web resources can be changed too; the change then lies on top of the managed solution, and `dv` says so.

`dv webresource` is based on the ideas of [XrmSync](https://github.com/context-and-oss/XrmSync) and [spkl](https://github.com/scottdurow/SparkleXrm).

### Form scripts

```powershell
dv form add-library --table account --form "Information" --library cts_/scripts/account.js
dv form add-handler --table account --form "Information" --event onload --library cts_/scripts/account.js --function Contoso.Account.onLoad
dv form add-handler --table account --form "Information" --event onchange --column name --library cts_/scripts/account.js --function Contoso.Account.onNameChange
dv form add-handler --table account --form "Information" --event tabstatechange --tab details --library cts_/scripts/account.js --function Contoso.Account.onDetails
dv form remove-handler --table account --form "Information" --event onload --library cts_/scripts/account.js --function Contoso.Account.onLoad
dv form remove-library --table account --form "Information" --library cts_/scripts/account.js
dv publish --table account                                   # take the changes live
```

`dv webresource deploy` uploads a script, `dv form` makes a form use it. `add-library` adds the script to a main or quick create form, and `add-handler` registers one of its functions for an event: `onload`, `onsave`, `onchange` of a column or `tabstatechange` of a tab. `add-handler` also adds the script when the form does not have it yet, so `add-library` is only needed for scripts without handlers, such as XrmQuery.

- **`--form`** takes the name or the ID. Dataverse returns the name in the language of the signed-in user, so use the ID in a pipeline, and when several forms have the name. A deactivated form is found by name only when no active form has it.
- **A second run changes nothing.** A function counts as registered when the form calls it from the same script on the same event. If its settings are not the ones asked for, `dv` leaves it as it is and lists them under `differences`; remove it and add it again to change them.
- **Tabs** are named by `--tab` with their name or ID, not their label. The main form that Dataverse creates with a table has a tab without a name; the error for an unknown tab lists its ID.
- **Order.** Scripts and functions go behind the ones that are there. `add-library --first` puts a script before the others, for a library that they use. A script that is on the form already is not moved.
- **Parameters.** The function gets the execution context as its first parameter, unless `--no-execution-context` is given. `--parameters "'name', 5"` adds more, written as in JavaScript.
- **Checked first.** The web resource must exist and be a script, the column or tab must be on the form. `dv` does not look into the script, so a mistyped function name shows only when the form runs.
- **Drafts.** A change builds on the unpublished version of the form and is saved as a draft. `hadDraft` says whether the form had unpublished changes before: publishing takes those live too.
- **One after another.** Do not run several `dv form` commands at the same time. Dataverse keeps the version that is saved last, so a change to the same form can get lost although the command succeeded.
- **Removing** what is not there changes nothing. `remove-library` fails with kind `conflict` while the form still calls functions of the script. The web resource itself stays.
- **Managed** forms can be changed too; the change then lies on top of the managed solution, and `dv` says so.

`dv form` does not add the form to a solution; `dv solution add-component --form <form-id>` does. Every command has `--dry-run`.

### Model-driven apps

```powershell
dv app add-component --app cts_sales --view <view-id> --dry-run    # show what would change, change nothing
dv app add-component --app cts_sales --view <view-id> --form <form-id>
dv publish --app cts_sales                                         # take the change live
```

`dv app add-component` adds existing system views and forms, dashboards included, to a model-driven app. Repeat `--view` and `--form` for more than one; all of them go into one request. `--app` takes the unique name; the error for an unknown app lists the ones there are. See [Existing components](#existing-components) for how to find the ID of a view or form.

- **The first one hides the others.** An app that selects no views of a table shows all of them. Once it selects one, it shows only that one. The result lists the views that disappear this way under `hidden`, with their IDs, so that you can add those you want to keep. Forms work the same way. `dv` compares only views or forms of the same type, such as main forms with main forms.
- **A second run changes nothing.** What the app holds already is listed under `unchanged`.
- **The table has to be in the app.** When it is missing, the view or form is added all the same, and `missingTables` names the table. Add it with `dv app sitemap add-subarea --table`, see [Site maps](#site-maps).
- **Drafts.** The change builds on the unpublished version of the app and is saved as a draft. Publishing the app also takes live what others changed in it.
- **Managed** apps can be changed too; the change then lies on top of the managed solution, and `dv` says so.

### Site maps

```powershell
dv app sitemap show --app cts_sales                       # areas, groups and subareas with their IDs
dv app sitemap create --app cts_sales --table account     # only for an app without a site map
dv app sitemap add-group --app cts_sales --area main_area --id cts_projects --title "Projects|1031=Projekte"
dv app sitemap add-subarea --app cts_sales --group cts_projects --table cts_project
dv app sitemap add-subarea --app cts_sales --after cts_project --url https://contoso.com/help --id cts_help --title Help
dv app sitemap move --app cts_sales --id cts_help --id cts_project --to cts_projects      # sort: first cts_help, then cts_project
dv app sitemap set-title --app cts_sales --id cts_help --title "Support|1031=Hilfe"
dv app sitemap remove --app cts_sales --id cts_help
dv publish --app cts_sales                                # take the changes live
```

The site map is the navigation of an app. It has areas, areas hold groups, and groups hold subareas, which open a page: a table (`--table`), a dashboard (`--dashboard`, by its ID), a web resource (`--web-resource`) or a web address (`--url`). Commands name an entry by its ID, which `show` lists. Every command that changes something has `--dry-run`.

- **Create.** Dataverse does not publish an app without a site map and does not save an empty one. `create` therefore adds one area, one group and one subarea; `--area`, `--area-title`, `--group` and `--group-title` replace the defaults `main_area`, `main_group` and the name of the app. The site map goes to the solution in `--solution`, by default the profile's.
- **Sort.** `move` takes `--before`, `--after` or `--to`, which puts entries at the end of an area or group. With several `--id`, the entries end up next to each other in the order given. `add-group` and `add-subarea` take `--before` and `--after` too, instead of `--area` or `--group`.
- **Tables come along.** A new subarea adds its table to the app when it is missing there, and `addedTable` names it. Removing the subarea leaves the table in the app.
- **A second run changes nothing.** An entry whose ID exists already is left as it is; `differences` says what it has otherwise than asked for.
- **Titles** take translations, as other labels do. A subarea without a title shows the plural name of its table.
- **Remove.** An area or group that is not empty needs `--with-contents`. The last subarea cannot be removed.
- **Drafts.** Changes build on the unpublished version and are saved as a draft. Site maps of Microsoft can have entries that show only under a condition. Dataverse leaves those out of a draft, so `dv` changes such a site map only while it has no draft: publish the app after each change.

### TypeScript

```powershell
dv typescript init                           # add the settings to dv_sync.json
dv typescript generate --dry-run             # show which files would change, change none
dv typescript generate                       # write the declarations
dv typescript generate --table account --table contact --output typings/XRM     # without dv_sync.json
```

`dv typescript generate` writes declarations for the tables, forms and choices of an environment, so that the compiler knows every column, control and option:

```ts
const form = context.getFormContext() as Form.account.Main.Information;
form.getAttribute("industrycode").setValue(account_industrycode.Consulting);

const contacts = await XrmQuery.retrieveMultiple((x) => x.contacts)
  .select((x) => [x.fullname])
  .promise();
```

The settings are in the section `typescript` of `dv_sync.json`:

```json
{
  "typescript": {
    "output": "typings/XRM",
    "language": 1033,
    "solutions": ["contoso_core"],
    "tables": ["account", "contact"],
    "jslib": "WebResources/cts_/lib"
  }
}
```

| Property | Meaning |
|---|---|
| `output` | The folder, relative to `dv_sync.json`. Defaults to `typings/XRM` |
| `language` | The language code of form names and choice labels, which become names of types. Defaults to the base language of the environment |
| `solutions` | Every table in these solutions gets declarations |
| `tables` | Further tables |
| `namespace` | The namespace of the interfaces for XrmQuery. Defaults to `XDT`; an empty text leaves it out |
| `jslib` | A folder for XrmQuery as JavaScript, to deploy as a web resource. Not one that a build empties. Without `jslib`, only the declarations are written |

- **The same result for everyone.** The names do not depend on the language of the person who runs the command. A text without a translation in `language` comes in the base language.
- **Coming from XrmDefinitelyTyped:** folders, files and type names are the same, so scripts compile as before. Differences are those of its version 6: columns with a custom control have their real type instead of `any`, and dashboards, cards and task flows have no declarations. Only tables that are named get declarations; XrmDefinitelyTyped also adds the ones that views refer to. The solutions and tables of `GenerateTypeScriptContext.fsx` go to `solutions` and `tables`, `web` to `namespace` and `jsLib` to `jslib`.
- **Inactive forms** are left out. Forms of a table with the same type and name are numbered: `Information`, `Information1`.
- **Files.** `dv` writes only files that changed. In `output`, the folders `Form`, `Web` and `_internal` belong to `dv`, and it deletes declarations in them that are no longer generated. In all other folders it only writes its own files. Commit them, so that a build needs no environment.
- **Web API 9.2** is the only version that is supported.
- **XrmQuery at run time.** With `jslib`, `dv` writes `dg.xrmquery.web.js` and `dg.xrmquery.web.min.js`. Deploy one of them and add it to the form before your scripts, with `dv form add-library --first`; `XrmQuery` and `Filter` are then global. A `dg.xrmquery.web.promise.min.js` in the folder is kept up to date too, because forms of older projects load it. XrmQuery uses Web API 9.2 and has no `setApiVersion`. A project that used an older version changes all its forms at once when it deploys the new file.
- **Nothing to install or prepare.** `dv` brings all files along and creates the folders. A new project starts with `dv typescript init` in an empty folder, which also fills in `jslib`.

The declarations and XrmQuery are those of [XrmDefinitelyTyped](https://github.com/context-and-oss/XrmDefinitelyTyped); see [THIRD-PARTY-NOTICES.md](https://github.com/crm-guys/dataverse-cli/blob/main/THIRD-PARTY-NOTICES.md).

### Labels and languages

Every option that takes a label (`--display-name`, `--plural-name`, `--description`, `--true-label`, `--false-label`, `--option`) takes all its languages in one value: the text in the default language first, then translations after `|` as `<lcid>=<text>`. A backslash escapes `|` and itself.

```powershell
dv table create --schema-name cts_project --display-name "Project|1031=Projekt|1036=Projet" ...
```

The default language is the first of these that names one: the command's `--language <lcid>` option, the profile's language (`dv profile create --language` or `dv profile set --language`), and the environment's base language. Every language must be provisioned in the environment, and every label needs a text in the base language, which Dataverse requires; `dv` checks both before it changes anything.

### Tables, columns and choices

These commands add components to an unmanaged solution: `--solution <unique-name>`, or the profile's solution. A run without a profile must pass `--solution`. Schema names must be lower case and start with the prefix of the solution's publisher, such as `cts_`. New tables, columns and choices can be used right away; none of these commands publishes customizations, because they change no existing form, view or label. Creating or deleting a table can take a few minutes; `dv` waits up to 10 minutes for such a change, where other requests time out after 2 minutes.

A create command whose table, column or choice exists already leaves it unchanged and succeeds; it only adds it to the solution if it is not in it. The result says which happened (`created`, `addedToSolution`). A name that exists as a different kind of component, such as a text column where a lookup was asked for, fails with the error kind `conflict`.

```powershell
dv table create --schema-name cts_project --display-name "Project" --plural-name "Projects" `
  --primary-column-display-name "Name"    # also --description, --ownership user|organization, --has-notes, --has-activities
dv table metadata cts_project             # the table and its columns
dv table metadata account --column createdon --column name   # these columns with their description and flags
dv table metadata account --column createdon --all-languages # labels and descriptions in every language
dv table delete cts_project --yes         # deletes the table and all its records
```

`dv table create` names the primary name column `<schema-name>name` unless `--primary-column-schema-name` is given; its maximum length is 100 unless `--primary-column-max-length` is given. `dv table delete` deletes custom tables only. Without `--yes` it asks on a terminal and fails everywhere else; a table that does not exist is not an error.

`dv table metadata` writes labels in your language: `displayName`, `pluralName` and `description` of the table, `displayName` and `description` of each column. Columns also have `isManaged`, `isCustomizable` and `isRenameable`; the display name of a column whose `isRenameable` is false cannot be changed. `--column <logical-name>`, once per column, limits the result to those columns and writes each with its description and flags; a column the table does not have is an error. `--all-languages` adds every language that has a text, by LCID: `displayNames`, `pluralNames` and `descriptions` with `--json`, such as `"displayNames": { "1031": "Erstellt am", "1033": "Created On" }`, and every language in the text output of `--column`. Without it, these fields are left out. A label changed through the Web API shows here right away, before the table is published.

`dv column add <type>` adds a column of one of these types to `--table`. Every type takes `--schema-name`, `--display-name`, `--description` and `--required none|recommended|required`:

| Type | Options |
|---|---|
| `text` | `--max-length` (1 to 4000, default 100) |
| `memo` | `--max-length` (1 to 1048576, default 2000) |
| `integer` | `--min`, `--max` |
| `decimal` | `--precision` (0 to 10, default 2), `--min`, `--max` |
| `boolean` | `--true-label`, `--false-label` (both required), `--default-true` |
| `date` | a date without time, stored without time zone conversion |
| `datetime` | `--time-zone-independent` |
| `choice`, `multichoice` | `--option <label>` once per option, or `--global-choice <name>` |
| `lookup` | `--target <table>` |
| `customer` | a lookup to account or contact |
| `polymorphic` | `--target <table>` once per table, at least two |
| `image` | `--max-size-kb` (1 to 30720, default 10240), `--store-full-image` |

```powershell
dv column add text --table cts_project --schema-name cts_code --display-name "Code|1031=Kennung" --max-length 20 --required required
dv column add choice --table cts_project --schema-name cts_stage --display-name "Stage" --option "Open" --option "Closed"
dv column add lookup --table cts_project --schema-name cts_accountid --display-name "Account" --target account
dv choice create --schema-name cts_priority --display-name "Priority" --option "Low" --option "High"
```

Choice options get the values `<option value prefix> × 10000`, plus 1 for each option after the first, from the publisher of the solution. Lookups delete the link, not the record, when the referenced record is deleted.

Before it creates a column, `dv column add` adds the column's table, and the tables a lookup, customer or polymorphic column refers to, such as account, to the solution as a shell, without their columns, forms, views or properties. Left to Dataverse, creating the column would add them with their properties, and importing the solution would overwrite those in the target environment. A table the solution holds already, in any form, stays as it is. The result lists the tables added as a shell (`tablesAddedToSolution`).

```powershell
dv column update --table opportunity --column createdon --language 1031 --display-name "Erstellt am"
dv column update --table cts_project --column cts_code --description "Internal code|1031=Interner Code"
```

`dv column update` changes the display name or description of a column that exists already, also a system column of a managed table. Only the languages given change; every other language keeps its text. The labels are written as for `dv column add`, but may leave out the base language. The column then goes into the solution, `--solution` or the profile's, with its table as a shell when the solution does not hold it yet, so that an export carries the new labels without the table's properties. A label that has the text already is not sent again, and the result says `changed: false`. The new text shows in `dv table metadata` right away; apps show it once the table is published with `dv publish --table <table>`.

`dv` reads the column back after the change, because Dataverse accepts a change it ignores. It does so for logical columns such as `owningteam` and `owninguser` (`IsLogical` true), whatever `isRenameable` says. Such a change fails with error kind `notApplied`, and the column is not added to the solution.

### Records

```powershell
dv record query --table account --select name,revenue --filter "statecode eq 0" --orderby "name" --top 50
dv record query --fetchxml accounts.xml              # a file, or the FetchXML itself
dv record create --table account --data '{"name": "Contoso"}'    # prints the new record's ID
dv record update --table account --id <guid> --data-file changes.json
```

Tables are given by logical name. `dv record query` reads every page, up to `--top` records; FetchXML queries are paged with the paging cookie unless they set `top` or `page`. `--formatted-values` adds Dataverse's formatted values, such as choice labels, as annotations; the text output shows them in place of the raw values. With `--json`, the result is `{"table": "account", "count": 1, "records": [...]}`, with the records as the Web API returns them. Values for `create` and `update` are a JSON object as the Web API takes it, including `@odata.bind` for lookups. `dv record update` never creates a record. `dv record create` is not idempotent: every run creates a record.

Forms (`systemform`), views (`savedquery`), charts (`savedqueryvisualization`) and web resources (`webresource`) have an unpublished version that people change in the maker portal, and `dv record query` reads the published one. `--unpublished` reads the unpublished version, drafts included. `dv record update` on one of these tables replaces the draft, so it first compares the draft with the published version (with the same limits as `dv publish`). When they differ, possibly because of someone else's work in progress, it changes nothing and fails with error kind `unpublishedChanges`, naming the `columns` that differ. `--overwrite-draft` replaces the draft anyway.

```powershell
dv record query --table systemform --unpublished --select formid,name,formxml --filter "formid eq <guid>"
dv record update --table systemform --id <guid> --data-file form.json --overwrite-draft
```

### Scripting

Every command accepts `--profile` and `--json`. With `--json`, standard output receives exactly one JSON document: the result, or on failure an error object such as `{"error": {"kind": "dataverse", "message": "...", "status": 403, "code": "0x80040220"}}`. Messages for people go to standard error.

Output written to a file or a pipe is UTF-8, also on Windows, whatever code page the console has; a console shows every character as it is. PowerShell decodes the output of programs with the console's code page, so run `[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new()` before reading `dv` output into a variable or a cmdlet, as for other programs that write UTF-8.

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
| `readOnlyProfile` | 1 | The command would change the environment of a read-only profile; `profile` and `environment` name them, and nothing was changed |
| `conflict` | 1 | A table, column or choice to create exists as a different kind of component, or something else blocks the change, such as a function that a form still calls from a script to remove; the message says what |
| `unpublishedChanges` | 1 | `dv record update` or `dv webresource deploy` would replace a draft of a form, view, chart or web resource that differs from the published version; `table`, `id`, `name` and `columns` describe it, and `drafts` lists every one when there are several |
| `signInRequired` | 1 | The profile has not signed in, or its sign-in has expired; run `dv auth login` |
| `signInCancelled` | 1 | The sign-in was cancelled in the browser |
| `approvalRequired` | 1 | The tenant has not approved the app; `adminConsentUrl` and `loginCommand` are the ways out |
| `tokenCacheUnavailable` | 1 | No encrypted token cache on this machine, and no opt-in to an unencrypted one |
| `authentication` | 1 | Entra rejected the sign-in, for example an invalid client secret; `entraErrorCode` holds its `AADSTS` code |
| `notApplied` | 1 | `dv column update` changed a label, but Dataverse kept the old text; `table`, `column`, `labels` (the languages of each label) and `isLogical` describe it |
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

See [CONTRIBUTING.md](https://github.com/crm-guys/dataverse-cli/blob/main/CONTRIBUTING.md). Report security issues as described in [SECURITY.md](https://github.com/crm-guys/dataverse-cli/blob/main/SECURITY.md), not in public issues.

## License

[MIT](https://github.com/crm-guys/dataverse-cli/blob/main/LICENSE). The two Dataverse SDK DLLs in the package belong to Microsoft and are not under MIT; their terms and the notices for the projects `dv` builds on are in [THIRD-PARTY-NOTICES.md](https://github.com/crm-guys/dataverse-cli/blob/main/THIRD-PARTY-NOTICES.md).
