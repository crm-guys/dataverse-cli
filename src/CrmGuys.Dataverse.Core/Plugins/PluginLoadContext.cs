using System.Reflection;
using System.Runtime.Loader;

namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>
/// Loads a plugin assembly with the dependencies next to it, apart from dv's own assemblies.
/// When the Dataverse SDK is not next to it, the copy that comes with dv is used.
/// Files are read into memory, so a build can overwrite them while dv runs.
/// </summary>
internal sealed class PluginLoadContext(string folder) : AssemblyLoadContext("plugin", isCollectible: true)
{
    private static readonly string FrameworkFolder = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
    private static readonly string SdkFolder = Path.Combine(AppContext.BaseDirectory, "sdk");

    /// <summary>Loads an assembly from its bytes.</summary>
    /// <param name="content">The bytes of the file.</param>
    /// <returns>The assembly.</returns>
    internal Assembly Load(ReadOnlyMemory<byte> content)
    {
        using var stream = new MemoryStream(content.ToArray());
        return LoadFromStream(stream);
    }

    /// <inheritdoc/>
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // a .NET Framework build of System.* next to the plugin does not run on .NET
        if (File.Exists(Path.Combine(FrameworkFolder, assemblyName.Name + ".dll")))
        {
            return null;
        }

        var path = Path.Combine(folder, assemblyName.Name + ".dll");
        if (!File.Exists(path) && assemblyName.Name is "Microsoft.Xrm.Sdk" or "Microsoft.Crm.Sdk.Proxy")
        {
            path = Path.Combine(SdkFolder, assemblyName.Name + ".dll");
        }

        return File.Exists(path) ? Load(File.ReadAllBytes(path)) : null;
    }
}
