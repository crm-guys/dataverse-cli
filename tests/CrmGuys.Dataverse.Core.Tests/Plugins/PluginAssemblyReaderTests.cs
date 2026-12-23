using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using CrmGuys.Dataverse.Core.Plugins;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Plugins;

public sealed class PluginAssemblyReaderTests
{
    [Fact]
    public void Reads_the_identity_and_all_classes_of_a_net_framework_assembly()
    {
        var assembly = PluginAssemblyReader.Read(Fixtures.PathOf("DaxifPlugins"));

        Assert.Equal("DaxifPlugins", assembly.Name);
        Assert.Equal("1.2.0.0", assembly.Version);
        Assert.Equal("neutral", assembly.Culture);
        Assert.Null(assembly.PublicKeyToken);
        Assert.Contains("DaxifPlugins.ManualPlugin", assembly.ClassNames);
        Assert.Equal(["DaxifPlugins.AccountPlugin", "DaxifPlugins.AnyTablePlugin", "DaxifPlugins.dvtest_sum"], assembly.Types.Select(t => t.Name));
    }

    [Fact]
    public void Reads_steps_and_images_in_the_format_of_Daxif()
    {
        var type = PluginAssemblyReader.Read(Fixtures.PathOf("DaxifPlugins")).Types.Single(t => t.Name == "DaxifPlugins.AccountPlugin");

        Assert.Equal(
            [
                "DaxifPlugins.AccountPlugin: Synchronous Post Update of account",
                "DaxifPlugins.AccountPlugin: Synchronous Pre Create of account",
                "DaxifPlugins.AccountPlugin: Asynchronous Post Delete of account",
            ],
            type.Steps.Select(s => s.Name));
        var update = type.Steps[0];
        Assert.Equal(("Update", "account", 40, false, 1), (update.Message, update.Table, update.Stage, update.IsAsync, update.Rank));
        Assert.Equal(["name", "fax"], update.FilterColumns);
        Assert.Null(update.RunAsUser);
        var image = Assert.Single(update.Images);
        Assert.Equal(("Before", "Before", 0), (image.Name, image.Alias, image.Kind));
        Assert.Equal(["name"], image.Columns);
        Assert.Equal(5, type.Steps[1].Rank);
        Assert.True(type.Steps[2].IsAsync);
    }

    [Fact]
    public void A_step_without_table_applies_to_every_table()
    {
        var type = PluginAssemblyReader.Read(Fixtures.PathOf("DaxifPlugins")).Types.Single(t => t.Name == "DaxifPlugins.AnyTablePlugin");

        var step = Assert.Single(type.Steps);
        Assert.Null(step.Table);
        Assert.Equal("DaxifPlugins.AnyTablePlugin: Synchronous Post Associate of any Entity", step.Name);
    }

    [Fact]
    public void Reads_a_custom_api_in_the_format_of_Daxif()
    {
        var api = PluginAssemblyReader.Read(Fixtures.PathOf("DaxifPlugins")).Types.Single(t => t.CustomApi is not null).CustomApi!;

        Assert.Equal("dvtest_sum", api.UniqueName);
        Assert.Null(api.Description);
        Assert.Equal(new CustomApiParameter("Amount", "Amount", "Amount", null, 7, null, true, false), Assert.Single(api.RequestParameters));
        Assert.Equal(new CustomApiParameter("Result", "Result", "Result", null, 10, null, false, false), Assert.Single(api.ResponseProperties));
    }

    [Fact]
    public void Reads_steps_of_the_base_class_from_the_plugins_package()
    {
        var types = PluginAssemblyReader.Read(Fixtures.PathOf("PackagePlugins")).Types;

        Assert.Equal(["PackagePlugins.AccountPlugin", "PackagePlugins.MessagePlugin", "PackagePlugins.SumApi"], types.Select(t => t.Name));
        var update = Assert.Single(types[0].Steps);
        Assert.Equal(("Update", "account", 40, true, 3), (update.Message, update.Table, update.Stage, update.IsAsync, update.Rank));
        Assert.Equal(["name", "numberofemployees", "accountid", "fax"], update.FilterColumns);
        Assert.Equal(new Guid("11111111-1111-1111-1111-111111111111"), update.RunAsUser);
        Assert.Equal(
            ["PreImage/PreImage/0/name", "After/AfterAlias/1/fax,name", "Both/Both/2/"],
            update.Images.Select(i => $"{i.Name}/{i.Alias}/{i.Kind}/{string.Join(',', i.Columns)}"));
        Assert.Equal(
            [("Associate", null, 40), ("Create", "contact", 20), ("cts_Approve", "account", 10)],
            types[1].Steps.Select(s => (s.Message, s.Table, s.Stage)));
    }

    [Fact]
    public void Reads_a_custom_api_of_the_base_class_from_the_plugins_package()
    {
        var api = PluginAssemblyReader.Read(Fixtures.PathOf("PackagePlugins")).Types.Single(t => t.CustomApi is not null).CustomApi!;

        Assert.Equal(("cts_sum", "Adds numbers", "prvReadAccount"), (api.UniqueName, api.Description, api.ExecutePrivilege));
        Assert.Equal((1, "account", 1), (api.BindingType, api.BoundTable, api.AllowedStepType));
        Assert.True(api is { IsFunction: true, IsPrivate: true, EnabledForWorkflow: true, IsCustomizable: true });
        Assert.Equal(
            [
                new CustomApiParameter("Amount", "Amount", "Amount", null, 7, null, true, false),
                new CustomApiParameter("Target2", "Target2", "Second", null, 5, "account", false, false),
            ],
            api.RequestParameters);
        Assert.Equal(new CustomApiParameter("Result", "Result", "Result", null, 10, null, false, false), Assert.Single(api.ResponseProperties));
    }

    [Fact]
    public void Reads_steps_and_custom_apis_of_XrmPluginCore()
    {
        var assembly = PluginAssemblyReader.Read(Fixtures.PathOf("CorePlugins"));

        var step = Assert.Single(assembly.Types.Single(t => t.Name == "CorePlugins.AccountPlugin").Steps);
        Assert.Equal("CorePlugins.AccountPlugin: Asynchronous Post Update of account", step.Name);
        Assert.Equal(("Update", "account", 40, 3, true), (step.Message, step.Table, step.Stage, step.Rank, step.DeleteJobOnSuccess));
        Assert.Equal(["name", "fax"], step.FilterColumns);
        Assert.Equal("Before", Assert.Single(step.Images).Name);

        var api = assembly.Types.Single(t => t.Name == "CorePlugins.SumApi").CustomApi!;
        Assert.Equal("sum", api.UniqueName);
        Assert.Equal(("Amount", 7, true), (api.RequestParameters[0].UniqueName, api.RequestParameters[0].Type, api.RequestParameters[0].IsOptional));
        Assert.Equal(("Result", 10), (api.ResponseProperties[0].UniqueName, api.ResponseProperties[0].Type));
    }

    [Fact]
    public void Does_not_lock_the_file()
    {
        using var temp = new TempDirectory();
        var copy = temp.Combine("DaxifPlugins.dll");
        File.Copy(Fixtures.PathOf("DaxifPlugins"), copy);
        File.Copy(Path.Combine(Path.GetDirectoryName(Fixtures.PathOf("DaxifPlugins"))!, "Microsoft.Xrm.Sdk.dll"), temp.Combine("Microsoft.Xrm.Sdk.dll"));

        PluginAssemblyReader.Read(copy);

        File.Delete(copy);
        Assert.False(File.Exists(copy));
    }

    [Theory]
    [InlineData("DaxifPlugins")]
    [InlineData("CorePlugins")]
    public void Reads_the_same_registrations_without_the_sdk_in_the_folder(string fixture)
    {
        var original = Fixtures.PathOf(fixture);
        using var temp = new TempDirectory();
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(original)!, "*.dll")
            .Where(f => Path.GetFileName(f) is not ("Microsoft.Xrm.Sdk.dll" or "Microsoft.Crm.Sdk.Proxy.dll")))
        {
            File.Copy(file, temp.Combine(Path.GetFileName(file)));
        }

        var types = PluginAssemblyReader.Read(temp.Combine(fixture + ".dll")).Types;

        Assert.NotEmpty(types);
        Assert.Equivalent(PluginAssemblyReader.Read(original).Types, types, strict: true);
    }

    [Theory]
    [InlineData("Microsoft.Xrm.Sdk")]
    [InlineData("Microsoft.Crm.Sdk.Proxy")]
    public void An_sdk_in_the_folder_wins_over_the_one_of_dv(string name)
    {
        using var temp = new TempDirectory();
        var content = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Fixtures.PathOf("DaxifPlugins"))!, name + ".dll"));
        File.WriteAllBytes(temp.Combine(name + ".dll"), content);

        Assert.Equal(ModuleId(content), LoadFrom(temp.Path, name));
        File.Delete(temp.Combine(name + ".dll"));
        Assert.Equal(ModuleId(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "sdk", name + ".dll"))), LoadFrom(temp.Path, name));
    }

    private static Guid LoadFrom(string folder, string name)
    {
        var context = new PluginLoadContext(folder);
        try
        {
            return context.LoadFromAssemblyName(new AssemblyName(name)).ManifestModule.ModuleVersionId;
        }
        finally
        {
            context.Unload();
        }
    }

    private static Guid ModuleId(byte[] content)
    {
        using var file = new PEReader(new MemoryStream(content));
        var reader = file.GetMetadataReader();
        return reader.GetGuid(reader.GetModuleDefinition().Mvid);
    }

    [Fact]
    public void A_missing_dependency_is_an_error_instead_of_a_missing_registration()
    {
        using var temp = new TempDirectory();
        var copy = temp.Combine("CorePlugins.dll");
        File.Copy(Fixtures.PathOf("CorePlugins"), copy);

        var error = Assert.Throws<InputException>(() => PluginAssemblyReader.Read(copy));

        Assert.Contains("XrmPluginCore", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_is_no_assembly_is_an_input_error()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("text.dll");
        File.WriteAllText(file, "no assembly");

        Assert.Throws<InputException>(() => PluginAssemblyReader.Read(file));
        Assert.Throws<InputException>(() => PluginAssemblyReader.Read(temp.Combine("missing.dll")));
    }
}
