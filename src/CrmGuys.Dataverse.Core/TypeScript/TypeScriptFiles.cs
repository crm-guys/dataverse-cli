using System.Reflection;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Reads the files that <c>dv</c> brings along from the folder <c>typescript</c> of its repository.</summary>
internal static class TypeScriptFiles
{
    /// <summary>XrmQuery for browsers without promises, a name that forms of older projects still load.</summary>
    internal const string PromiseLibrary = "dg.xrmquery.web.promise.min.js";

    /// <summary>XrmQuery, minified.</summary>
    internal const string MinifiedLibrary = "dg.xrmquery.web.min.js";

    /// <summary>Reads the files of a folder.</summary>
    /// <param name="folder"><c>types</c> or <c>lib</c>.</param>
    /// <returns>The name and content of each file.</returns>
    internal static IEnumerable<(string Name, string Content)> Read(string folder)
    {
        var prefix = $"typescript/{folder}/";
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            yield return (resource[prefix.Length..], reader.ReadToEnd().ReplaceLineEndings("\n"));
        }
    }
}
