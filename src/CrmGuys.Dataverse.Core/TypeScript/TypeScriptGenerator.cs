using System.Reflection;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Makes the declaration files, in the folders and with the names of XrmDefinitelyTyped.</summary>
internal static class TypeScriptGenerator
{
    private const string StaticResource = "typescript/";

    /// <summary>Makes the files.</summary>
    /// <param name="environment">What the environment holds.</param>
    /// <param name="settings">What to generate.</param>
    /// <returns>The content of each file by its path below the output folder, with <c>/</c> between folders.</returns>
    /// <exception cref="InputException">A form cannot be read.</exception>
    internal static IReadOnlyDictionary<string, string> Generate(EnvironmentModel environment, TypeScriptSettings settings)
    {
        // two names that differ only in case are one file on Windows, so they share it everywhere
        var files = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var choice in environment.Tables.SelectMany(t => t.Choices).DistinctBy(c => c.Name))
        {
            Add($"_internal/Enum/{choice.Name}", ChoiceDeclarations.Choice(choice));
        }

        Add("_internal/Enum/LCID", ChoiceDeclarations.Languages(environment.Languages));
        Add("_internal/WebResources", ChoiceDeclarations.Images(environment.Images));

        var tables = new TableDeclarations(settings.Namespace, environment.Tables);
        Add("_internal/web-entities", tables.Shared());
        foreach (var table in environment.Tables)
        {
            Add($"Web/{table.LogicalName}", tables.Table(table));
        }

        var forms = Forms(environment);
        var formDeclarations = new FormDeclarations(forms.ToDictionary(f => f.Id));
        foreach (var form in forms)
        {
            Add($"Form/{form.Table}/{form.Type}/{form.Name}", formDeclarations.Form(form));
        }

        if (settings.StaticTypes)
        {
            foreach (var (name, content) in StaticTypes())
            {
                files.Add(name, content);
            }
        }

        return files;

        void Add(string name, IEnumerable<string> lines)
        {
            var path = $"{name}.d.ts";
            files[path] = files.GetValueOrDefault(path) + string.Concat(lines.Select(line => line + "\n"));
        }
    }

    private static List<FormModel> Forms(EnvironmentModel environment)
    {
        var tables = environment.Tables.ToDictionary(t => t.LogicalName);
        var reader = new FormReader(environment.Processes);

        // forms with the same name are numbered in the order of their IDs, which stays the same
        return [.. environment.Forms
            .Where(f => FormReader.IsIncluded(f) && tables.ContainsKey(f.Table))
            .Select(f => reader.Read(f, tables[f.Table]))
            .GroupBy(f => (f.Table, f.Type, f.Name))
            .SelectMany(group => group.OrderBy(f => f.Id).Select((f, i) => i == 0 ? f : f with { Name = $"{f.Name}{i}" }))];
    }

    private static IEnumerable<(string Name, string Content)> StaticTypes()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(StaticResource, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            yield return (resource[StaticResource.Length..], reader.ReadToEnd().ReplaceLineEndings("\n"));
        }
    }
}
