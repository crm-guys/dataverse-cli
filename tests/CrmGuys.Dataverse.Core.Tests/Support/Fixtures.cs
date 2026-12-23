using System.Globalization;
using System.Reflection;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>Finds the plugin assemblies the tests are built with.</summary>
internal static class Fixtures
{
    /// <summary>Gets the path of the .NET Framework build of a fixture.</summary>
    /// <param name="name">The assembly name.</param>
    /// <returns>The path of the DLL.</returns>
    internal static string PathOf(string name)
    {
        var pattern = typeof(Fixtures).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "FixtureOutput").Value!;
        return string.Format(CultureInfo.InvariantCulture, pattern, name);
    }
}
