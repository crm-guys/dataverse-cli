# CrmGuys.Dataverse.Plugins

Base classes and enums for Dataverse plugins and custom APIs. A plugin registers its steps in code, and `dv plugin deploy` from [CrmGuys.Dataverse.Cli](https://www.nuget.org/packages/CrmGuys.Dataverse.Cli) deploys them. [Daxif](https://github.com/delegateas/Daxif) and [XrmMockup](https://github.com/delegateas/XrmMockup) read the same format.

## Start a plugin project

Create `Contoso.Plugins.csproj` for .NET Framework 4.6.2, which Dataverse runs. The package brings the Dataverse SDK (`Microsoft.CrmSdk.CoreAssemblies`).

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net462</TargetFramework>
    <LangVersion>latest</LangVersion>
    <SignAssembly>true</SignAssembly>
    <AssemblyOriginatorKeyFile>Contoso.Plugins.snk</AssemblyOriginatorKeyFile>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="CrmGuys.Dataverse.Plugins" Version="<version>" />
    <PackageReference Include="ILRepack.Lib.MSBuild.Task" Version="2.0.48" PrivateAssets="all" />
  </ItemGroup>

</Project>
```

`sn -k Contoso.Plugins.snk` in a Visual Studio developer prompt creates the key.

## Merge the package into the plugin DLL

Dataverse loads only the plugin DLL. Without the merge, the deployment succeeds, but every plugin fails at run time because `CrmGuys.Dataverse.Plugins.dll` is missing.

Save this as `ILRepack.targets` next to the project file. `ILRepack.Lib.MSBuild.Task` finds it by its name:

```xml
<Project>
  <Target Name="ILRepacker" AfterTargets="Build">
    <ItemGroup>
      <InputAssemblies Include="$(TargetPath)" />
      <InputAssemblies Include="$(TargetDir)CrmGuys.Dataverse.Plugins.dll" />
    </ItemGroup>
    <ILRepack InputAssemblies="@(InputAssemblies)" OutputFile="$(TargetDir)merged/$(TargetFileName)"
      TargetKind="Dll" LibraryPath="$(TargetDir)" KeyFile="$(AssemblyOriginatorKeyFile)" />
  </Target>
</Project>
```

Deploy the DLL from the folder `merged`:

```powershell
dotnet build -c Release
dv plugin deploy bin/Release/net462/merged/Contoso.Plugins.dll --dry-run
```

Unit tests reference the project as usual and get the DLL that is not merged. A project that merges already, for example with ILMerge, only adds `CrmGuys.Dataverse.Plugins.dll` to its list. Microsoft does not support merged plugin assemblies officially.

## Plugins

```csharp
using CrmGuys.Dataverse.Plugins;

public class AccountPlugin : Plugin
{
    public AccountPlugin()
    {
        RegisterPluginStep<Account>(EventOperation.Update, ExecutionStage.PostOperation, OnUpdate)
            .AddFilteredAttributes(x => x.Name)
            .AddImage(ImageType.PreImage, x => x.Name);
    }

    private void OnUpdate(LocalPluginContext context)
    {
        var before = GetPreImage<Account>(context);
        context.Trace($"The name was {before?.Name}");
    }
}
```

- `Account` is an early-bound class. Without such classes, pass the table's name: `RegisterPluginStep(EventOperation.Update, ExecutionStage.PostOperation, OnUpdate, "account")`. Without a name the step applies to every table.
- A message that is not in `EventOperation`, such as a custom action, is passed as text: `RegisterPluginStep<Account>("cts_Approve", ...)`.
- `LocalPluginContext` has Dataverse as the user of the step (`OrganizationService`), as the user who caused the event (`InitiatingUserService`) and as the system user (`OrganizationAdminService`).

## Custom APIs

```csharp
using CrmGuys.Dataverse.Plugins;

public class SumApi : CustomAPI
{
    public SumApi()
    {
        RegisterCustomAPI("cts_sum", Sum)
            .AddRequestParameter("A", CustomApiParameterType.Integer)
            .AddRequestParameter("B", CustomApiParameterType.Integer)
            .AddResponseProperty("Result", CustomApiParameterType.Integer);
    }

    private void Sum(LocalPluginContext context)
    {
        var input = context.PluginExecutionContext.InputParameters;
        context.PluginExecutionContext.OutputParameters["Result"] = (int)input["A"] + (int)input["B"];
    }
}
```

## Extend the base class

Put a class of your own between `Plugin` and your plugins. `CustomAPI` has the same methods.

```csharp
using System;
using CrmGuys.Dataverse.Plugins;

public class ContosoContext : LocalPluginContext
{
    public ContosoContext(IServiceProvider serviceProvider) : base(serviceProvider) =>
        Accounts = new AccountRepository(OrganizationAdminService);

    public AccountRepository Accounts { get; }
}

public abstract class ContosoPlugin : Plugin
{
    protected override LocalPluginContext CreateContext(IServiceProvider serviceProvider) =>
        new ContosoContext(serviceProvider);

    protected override void OnException(LocalPluginContext context, Exception exception) =>
        context.Trace("Failed for user " + context.PluginExecutionContext.InitiatingUserId);
}
```

| Method | Called |
|---|---|
| `CreateContext` | first, to create the context for the handler |
| `OnExecuting` | before the handler |
| `OnExecuted` | after the handler, unless it failed |
| `OnException` | when one of the previous two or the handler failed; the exception is thrown again afterwards |

A handler gets its own context type with a cast: `((ContosoContext)context).Accounts`.

## Move from a copied Daxif base class

1. Delete the copied `Plugin.cs` with its enums and step classes, and add `using CrmGuys.Dataverse.Plugins;`.
2. Replace `Plugin.LocalPluginContext` with `LocalPluginContext`.
3. Register messages you had added to `EventOperation` as text.
4. Add the package's DLL to the merge.

`RegisterPluginStep`, its settings and `base(typeof(AccountPlugin))` stay as they are. `Logger` is null where Dataverse provides none. The base class does not trace the values of the target, which some copies do; add that in `OnExecuting` if you need it.
