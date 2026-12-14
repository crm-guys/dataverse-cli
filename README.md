# dataverse-cli

`dv` is a command-line tool for Microsoft Dataverse. It deploys plugins and web resources, and works with solutions and data, from a developer workstation or a CI/CD pipeline.

> **Status:** early development. No release has been published yet, and the tool has no commands beyond `--help` and `--version`. See the [roadmap](docs/roadmap.md) for what is planned.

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
