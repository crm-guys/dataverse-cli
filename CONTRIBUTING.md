# Contributing

Thanks for helping. This guide covers how to propose a change, how to build and test, and how releases work.

## Before you start

- **Open an issue first** for a new command or a behaviour change. Agreeing on the shape before writing code saves everyone a rewrite.
- **Check the scope.** `dv` is a Dataverse tool. The [roadmap](docs/roadmap.md) lists what is planned and what is deliberately out of scope (for example Azure DevOps, Entra administration, or what `pac` already does well).
- **Never commit secrets or customer data.** No client secrets, tokens, passwords, environment URLs of real customers, exported records, or customer names, not even in tests, fixtures, examples or commit messages. This repository is public and its history is permanent.

## Workflow

1. Fork the repository, or create a branch if you have write access: `feature/<short-name>` for new work, `bugfix/<short-name>` for fixes.
2. Make the change with tests (see below).
3. Commit in coherent steps. Commit titles are short, imperative and lower case, for example `add web resource push command`.
4. Open a pull request against `main`. CI builds and tests on Linux and Windows. A pull request merges once CI passes and a maintainer other than its author approves it; pushing new commits withdraws the approval. Maintainers merge by squash or rebase, so `main` has no merge commits.

## Build and test

Requires the .NET 10 SDK.

```powershell
dotnet build
dotnet test
```

The npm package in `npm` requires Node 22 or later:

```powershell
cd npm
npm ci
npm run build
npm test
```

The build also writes `npm/types/dg.xrmquery.web.d.ts`, which `dv` ships. Commit it when it changes; CI checks it.

Run the tool from source:

```powershell
dotnet run --project src/CrmGuys.Dataverse.Cli -- --help
```

## Code conventions

- **Layout:** `src/CrmGuys.Dataverse.Core` holds Dataverse logic (authentication, Web API access, deployment). `src/CrmGuys.Dataverse.Cli` holds commands, which parse options, call Core and format output. Commands contain no Dataverse logic of their own. `src/CrmGuys.Dataverse.Plugins` is a separate NuGet package with base classes for plugin projects; `dv` does not use it. `npm` is the npm package `@crm-guys/dataverse-webresources` for form scripts; `dv typescript generate` writes the declarations in `npm/types` into projects.
- **Tests:** every change to Core comes with unit tests. Code that talks to Dataverse goes through an interface or `HttpMessageHandler` that tests can replace; tests never call a real environment.
- **Docs:** public and internal types and members get XML documentation describing the contract. Comments explain what the code cannot say itself, nothing else.
- **Warnings are errors.** Fix the cause rather than suppressing the warning.
- **Output:** every command supports `--json` for machine-readable output on stdout; human-readable messages go to stderr when `--json` is set.

## Releasing

Maintainers release by tagging a commit on `main`:

```powershell
git fetch origin
git tag v0.1.0 origin/main
git push origin v0.1.0
```

The `release` workflow stops unless the tagged commit is on `main`, then builds, tests and packs with the version taken from the tag. Publishing waits until a maintainer other than the one who pushed the tag approves the run in the `release` environment. Before approving, check that the run's commit is on `main` and that the tag holds the intended version: the workflow runs as it is in the tagged commit, so its own check proves nothing for a commit that changes the workflow. After the approval, it publishes to nuget.org and npmjs.com with trusted publishing ([NuGet](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing), [npm](https://docs.npmjs.com/trusted-publishers)), so no API key is stored. All packages get the same version; a version with a suffix, such as `0.4.0-beta.1`, goes to npm under the tag `next`. A published version can be unlisted or deprecated but never replaced, so check the tag before pushing.

One-time setup, done once by a maintainer:

- On nuget.org, create the organization `crm-guys` so packages do not depend on one person's account, then create a trusted publishing policy owned by it: repository owner `crm-guys`, repository `dataverse-cli`, workflow file `release.yml`, environment `release`. The environment makes the approval binding: without it, a tagged commit could change the workflow to publish outside the `release` environment. The policy stays active only while the member who created it remains in the organization.
- In the GitHub repository settings, create the environment `release`. Limit its deployment branches and tags to the tag pattern `v*`, add the maintainers as required reviewers, turn on **Prevent self-review**, turn off **Allow administrators to bypass configured protection rules**, and add the secret `NUGET_USER`: the nuget.org username (profile name) of the member who created the policy, not an organization name or email address.
- Add a tag ruleset for `refs/tags/v*` that restricts creations, updates and deletions, with only the **Repository admin** role allowed to bypass it, so that nobody else can start a release or move a released tag.
- Request [ID prefix reservation](https://learn.microsoft.com/en-us/nuget/nuget-org/id-prefix-reservation) for `CrmGuys` by mail to account@nuget.org, naming the owner `crm-guys`.
- For the npm package, create the organization `crm-guys` on npmjs.com. npm accepts a trusted publisher only for a package that exists, so publish the first version by hand: in `npm`, run `npm version 0.0.1 --no-git-tag-version`, `npm publish`, then `git checkout package.json package-lock.json`. In the settings of the package, add GitHub Actions as trusted publisher (`crm-guys/dataverse-cli`, workflow file `release.yml`, environment `release`) and allow `npm publish`. Then add the variable `NPM_PUBLISH` with the value `true` in the GitHub repository settings; without it, the release leaves npm out. npm drops the trusted publisher when the first release does not follow within 2 days.
