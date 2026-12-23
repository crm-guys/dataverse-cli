using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins.Tests;

/// <summary>What Dataverse passes to a plugin, for one message.</summary>
internal sealed class FakeServices : IServiceProvider, ITracingService, IOrganizationServiceFactory
{
    private readonly Dictionary<string, object?> _execution = new()
    {
        ["MessageName"] = "Update",
        ["PrimaryEntityName"] = "account",
        ["Stage"] = 40,
        ["Mode"] = 0,
        ["UserId"] = Guid.NewGuid(),
        ["InitiatingUserId"] = Guid.NewGuid(),
        ["InputParameters"] = new ParameterCollection(),
        ["OutputParameters"] = new ParameterCollection(),
        ["PreEntityImages"] = new EntityImageCollection(),
        ["PostEntityImages"] = new EntityImageCollection(),
    };

    public FakeServices() => Execution = Fake<IPluginExecutionContext>(_execution);

    public IPluginExecutionContext Execution { get; }

    public List<string> Log { get; } = [];

    /// <summary>The users an organization service was created for, null for the system user.</summary>
    public List<Guid?> Users { get; } = [];

    public FakeServices With(string property, object value)
    {
        _execution[property] = value;
        return this;
    }

    public object? GetService(Type serviceType) =>
        serviceType == typeof(IPluginExecutionContext) ? Execution
        : serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Trace(string format, params object[] args) =>
        Log.Add(string.Format(CultureInfo.InvariantCulture, format, args));

    public IOrganizationService CreateOrganizationService(Guid? userId)
    {
        Users.Add(userId);
        return Fake<IOrganizationService>([]);
    }

    private static T Fake<T>(Dictionary<string, object?> values)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, PropertyProxy>();
        ((PropertyProxy)(object)proxy).Values = values;
        return proxy;
    }

    /// <summary>Answers property reads from a dictionary, or with the default of the type.</summary>
    [SuppressMessage("Performance", "CA1852", Justification = "DispatchProxy derives from it at run time.")]
    internal class PropertyProxy : DispatchProxy
    {
        internal Dictionary<string, object?> Values { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            Values.TryGetValue(targetMethod!.Name.Replace("get_", string.Empty, StringComparison.Ordinal), out var value) ? value
            : targetMethod.ReturnType.IsValueType && targetMethod.ReturnType != typeof(void) ? Activator.CreateInstance(targetMethod.ReturnType)
            : null;
    }
}
