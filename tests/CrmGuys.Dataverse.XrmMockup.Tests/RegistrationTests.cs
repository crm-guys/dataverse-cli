using System.Collections;
using System.Reflection;
using CrmGuys.Dataverse.Core.Plugins;
using DG.Tools.XrmMockup;
using Microsoft.Xrm.Sdk;
using XrmPluginCore.Interfaces.CustomApi;
using XrmPluginCore.Interfaces.Plugin;

namespace CrmGuys.Dataverse.XrmMockup.Tests;

/// <summary>
/// Checks that dv deploys what XrmMockup runs in unit tests: both read the same plugin classes,
/// XrmMockup with its own registration strategies.
/// </summary>
public sealed class RegistrationTests
{
    private const string Strategies = "DG.Tools.XrmMockup.Plugin.RegistrationStrategy";

    [Theory]
    [InlineData(typeof(DaxifPlugins.AccountPlugin), "DAXIF")]
    [InlineData(typeof(DaxifPlugins.AnyTablePlugin), "DAXIF")]
    [InlineData(typeof(PackagePlugins.AccountPlugin), "DAXIF")]
    [InlineData(typeof(PackagePlugins.MessagePlugin), "DAXIF")]
    [InlineData(typeof(CorePlugins.AccountPlugin), "XrmPluginCore")]
    public void Dv_reads_the_same_steps_as_XrmMockup(Type type, string strategy)
    {
        var expected = Analyze<IPluginStepConfig>(type, $"{Strategies}.{strategy}.PluginRegistrationStrategy").Select(Describe).Order().ToList();
        var actual = PluginAssemblyReader.Read(type.Assembly.Location).Types.Single(t => t.Name == type.FullName).Steps.Select(Describe).Order();

        Assert.NotEmpty(expected);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(typeof(DaxifPlugins.dvtest_sum), "DAXIF")]
    [InlineData(typeof(PackagePlugins.SumApi), "DAXIF")]
    [InlineData(typeof(CorePlugins.SumApi), "XrmPluginCore")]
    public void Dv_reads_the_same_custom_api_as_XrmMockup(Type type, string strategy)
    {
        var expected = Assert.Single(Analyze<ICustomApiConfig>(type, $"{Strategies}.{strategy}.CustomApiRegistrationStrategy"));
        var actual = PluginAssemblyReader.Read(type.Assembly.Location).Types.Single(t => t.Name == type.FullName).CustomApi!;

        Assert.Equal(expected.UniqueName, actual.UniqueName);
        Assert.Equal((int)expected.BindingType, actual.BindingType);
        Assert.Equal(expected.IsFunction, actual.IsFunction);
        Assert.Equal(expected.RequestParameters.Select(p => (p.UniqueName, TypeOf(p), p.IsOptional)), actual.RequestParameters.Select(p => (p.UniqueName, p.Type, p.IsOptional)));
        Assert.Equal(expected.ResponseProperties.Select(p => (p.UniqueName, TypeOf(p))), actual.ResponseProperties.Select(p => (p.UniqueName, p.Type)));
    }

    // for Daxif's format, XrmMockup keeps the declared number in a property of its own
    private static int TypeOf(IParameter parameter) =>
        parameter.GetType().GetProperty("TypeCode")?.GetValue(parameter) is { } code ? (int)code : (int)parameter.Type;

    private static IEnumerable<T> Analyze<T>(Type plugin, string strategyName)
    {
        var strategy = typeof(XrmMockup365).Assembly.GetType(strategyName, throwOnError: true)!;
        var constructor = strategy.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
        var instance = constructor.Invoke(new object?[constructor.GetParameters().Length]);
        var result = strategy.GetMethod("AnalyzeType")!.Invoke(instance, [(IPlugin)Activator.CreateInstance(plugin)!]);
        return ((IEnumerable)result!).Cast<T>().Where(r => r is not null);
    }

    private static string Describe(IPluginStepConfig s) => string.Join(
        '|',
        s.EventOperation,
        s.EntityLogicalName,
        (int)s.ExecutionStage,
        (int)s.ExecutionMode,
        s.ExecutionOrder,
        (int)s.Deployment,
        s.FilteredAttributes,
        s.ImpersonatingUserId is { } user && user != Guid.Empty ? user : null,
        s.AsyncAutoDelete,
        string.Join(';', s.ImageSpecifications.Select(i => $"{i.ImageName}/{i.EntityAlias}/{(int)i.ImageType}/{i.Attributes}")));

    private static string Describe(PluginStep s) => string.Join(
        '|',
        s.Message,
        s.Table,
        s.Stage,
        s.IsAsync ? 1 : 0,
        s.Rank,
        s.Deployment,
        string.Join(',', s.FilterColumns),
        s.RunAsUser,
        s.DeleteJobOnSuccess,
        string.Join(';', s.Images.Select(i => $"{i.Name}/{i.Alias}/{i.Kind}/{string.Join(',', i.Columns)}")));
}
