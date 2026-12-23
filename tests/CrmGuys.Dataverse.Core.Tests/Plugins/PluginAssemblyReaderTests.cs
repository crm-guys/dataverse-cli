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

    [Fact]
    public void A_missing_dependency_is_an_error_instead_of_a_missing_registration()
    {
        using var temp = new TempDirectory();
        var copy = temp.Combine("DaxifPlugins.dll");
        File.Copy(Fixtures.PathOf("DaxifPlugins"), copy);

        var error = Assert.Throws<InputException>(() => PluginAssemblyReader.Read(copy));

        Assert.Contains("Microsoft.Xrm.Sdk", error.Message, StringComparison.Ordinal);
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
