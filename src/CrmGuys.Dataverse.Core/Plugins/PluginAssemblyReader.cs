using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>
/// Reads a plugin assembly and the registrations its classes declare, in the formats XrmMockup
/// reads too: Daxif's <c>PluginProcessingStepConfigs</c> and <c>GetCustomAPIConfig</c> methods, and
/// the interfaces of XrmPluginCore. The registrations exist only in code, so dv creates an instance
/// of each plugin class and calls these methods. It never calls <c>Execute</c>.
/// </summary>
public static class PluginAssemblyReader
{
    private const string DaxifSteps = "PluginProcessingStepConfigs";
    private const string DaxifCustomApi = "GetCustomAPIConfig";
    private const string CoreSteps = "XrmPluginCore.IPluginDefinition";
    private const string CoreCustomApi = "XrmPluginCore.ICustomApiDefinition";

    /// <summary>Reads an assembly file.</summary>
    /// <param name="path">The path of the DLL, with its dependencies in the same folder.</param>
    /// <returns>The assembly with its registrations.</returns>
    /// <exception cref="InputException">The file is missing or no .NET assembly, or a class fails to give its registrations.</exception>
    public static PluginAssembly Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        byte[] content;
        AssemblyName name;
        HashSet<string> classes;
        try
        {
            content = File.ReadAllBytes(fullPath);
            name = AssemblyName.GetAssemblyName(fullPath);
            classes = ReadClassNames(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"Cannot read '{fullPath}': {ex.Message}", ex);
        }
        catch (BadImageFormatException ex)
        {
            throw new InputException($"'{fullPath}' is not a .NET assembly.", ex);
        }

        var token = name.GetPublicKeyToken();
        return new PluginAssembly(
            name.Name!,
            (name.Version ?? new Version(0, 0, 0, 0)).ToString(),
            string.IsNullOrEmpty(name.CultureName) ? "neutral" : name.CultureName,
            token is { Length: > 0 } ? Convert.ToHexStringLower(token) : null,
            content,
            classes,
            ReadTypes(Path.GetDirectoryName(fullPath)!, content));
    }

    private static HashSet<string> ReadClassNames(byte[] content)
    {
        using var stream = new MemoryStream(content);
        using var file = new PEReader(stream);
        if (!file.HasMetadata)
        {
            throw new BadImageFormatException();
        }

        var reader = file.GetMetadataReader();
        return [.. reader.TypeDefinitions.Select(handle => FullName(reader, handle))];
    }

    private static string FullName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var name = reader.GetString(type.Name);
        var parent = type.GetDeclaringType();
        return !parent.IsNil ? $"{FullName(reader, parent)}+{name}"
            : type.Namespace.IsNil ? name
            : $"{reader.GetString(type.Namespace)}.{name}";
    }

    private static List<PluginType> ReadTypes(string folder, byte[] content)
    {
        var context = new PluginLoadContext(folder);
        try
        {
            var types = new List<PluginType>();
            var errors = new List<string>();
            foreach (var type in LoadTypes(context.Load(content)).Where(t => t.IsVisible && t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }))
            {
                try
                {
                    if (ReadType(type) is { } plugin)
                    {
                        types.Add(plugin);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    errors.Add($"{type.FullName}: {Describe(ex)}");
                }
            }

            return errors.Count == 0
                ? [.. types.OrderBy(t => t.Name, StringComparer.Ordinal)]
                : throw new InputException($"Cannot read the plugin registrations:\n  {string.Join("\n  ", errors)}");
        }
        finally
        {
            context.Unload();
        }
    }

    private static Type[] LoadTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            // workflow activities need assemblies that exist only in .NET Framework; they have no steps
            var reasons = ex.LoaderExceptions.OfType<Exception>()
                .Where(e => e is not FileNotFoundException { FileName: { } file } || !IsWorkflowAssembly(file))
                .Select(e => e.Message)
                .Distinct()
                .Take(5)
                .ToList();
            return reasons.Count == 0
                ? [.. ex.Types.OfType<Type>()]
                : throw new InputException(
                    $"Cannot load every class of the assembly. Its dependencies, apart from the Dataverse SDK, must be in the same folder.\n  {string.Join("\n  ", reasons)}",
                    ex);
        }
    }

    private static bool IsWorkflowAssembly(string name) =>
        name.StartsWith("System.Activities", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.Xrm.Sdk.Workflow", StringComparison.Ordinal);

    private static PluginType? ReadType(Type type)
    {
        var daxifSteps = type.GetMethod(DaxifSteps, Type.EmptyTypes);
        var daxifApi = type.GetMethod(DaxifCustomApi, Type.EmptyTypes);
        var interfaces = type.GetInterfaces();
        var coreSteps = interfaces.FirstOrDefault(i => i.FullName == CoreSteps)?.GetMethod("GetRegistrations");
        var coreApi = interfaces.FirstOrDefault(i => i.FullName == CoreCustomApi)?.GetMethod("GetRegistration");
        if (daxifSteps is null && daxifApi is null && coreSteps is null && coreApi is null)
        {
            return null;
        }

        var instance = CreateInstance(type);
        var steps = new List<PluginStep>();
        if (coreSteps is not null)
        {
            steps.AddRange(Items(coreSteps.Invoke(instance, null)).Select(s => CoreStep(type, s)));
        }

        // XrmMockup would run a step twice that is declared in both formats, Dataverse has it once
        if (steps.Count == 0 && daxifSteps is not null)
        {
            steps.AddRange(Items(daxifSteps.Invoke(instance, null)).Select(s => DaxifStep(type, (ITuple)s)));
        }

        var api = coreApi?.Invoke(instance, null) is { } core ? CoreApi(core)
            : daxifApi?.Invoke(instance, null) is ITuple daxif ? DaxifApi(daxif)
            : null;
        return new PluginType(type.FullName!, steps, api);
    }

    // Dataverse also creates plugins through a constructor that takes the step's configuration
    private static object CreateInstance(Type type)
    {
        foreach (var parameters in new Type[][] { [], [typeof(string)], [typeof(string), typeof(string)] })
        {
            if (type.GetConstructor(parameters) is { } constructor)
            {
                return constructor.Invoke(new object?[parameters.Length]);
            }
        }

        throw new InputException("a plugin class needs a public constructor without parameters.");
    }

    private static PluginStep DaxifStep(Type type, ITuple config)
    {
        var step = (ITuple)config[0]!;
        var extended = (ITuple)config[1]!;
        return Step(
            type,
            message: Text(step[2]),
            table: Text(step[3]),
            stage: Number(step[1]),
            mode: Number(extended[1]),
            deployment: Number(extended[0]),
            rank: Number(extended[3]),
            filter: Text(extended[4]),
            user: Id(extended[5]),
            deleteJob: false,
            [.. Items(config[2]).Cast<ITuple>().Select(i => Image(Text(i[0]), Text(i[1]), Number(i[2]), Text(i[3])))]);
    }

    private static PluginStep CoreStep(Type type, object config) => Step(
        type,
        message: Text(Property(config, "EventOperation")),
        table: Text(Property(config, "EntityLogicalName")),
        stage: Number(Property(config, "ExecutionStage")),
        mode: Number(Property(config, "ExecutionMode")),
        deployment: Number(Property(config, "Deployment")),
        rank: Number(Property(config, "ExecutionOrder")),
        filter: Text(Property(config, "FilteredAttributes")),
        user: Id(Property(config, "ImpersonatingUserId")),
        deleteJob: Flag(Property(config, "AsyncAutoDelete")),
        [.. Items(Property(config, "ImageSpecifications")).Select(i => Image(
            Text(Property(i, "ImageName")),
            Text(Property(i, "EntityAlias")),
            Number(Property(i, "ImageType")),
            Text(Property(i, "Attributes"))))]);

    private static PluginStep Step(
        Type type,
        string? message,
        string? table,
        int stage,
        int mode,
        int deployment,
        int rank,
        string? filter,
        Guid? user,
        bool deleteJob,
        IReadOnlyList<PluginImage> images)
    {
        if (message is null)
        {
            throw new InputException("a step has no message.");
        }

        var isAsync = mode == 1;
        return new PluginStep
        {
            TypeName = type.FullName!,
            Message = message,
            Table = table,
            Stage = stage,
            IsAsync = isAsync,
            Name = PluginStep.CreateName(type.FullName!, isAsync, stage, message, table),
            Rank = rank,
            Deployment = deployment,
            FilterColumns = Columns(filter),
            RunAsUser = user,
            DeleteJobOnSuccess = isAsync && deleteJob,
            Images = images,
        };
    }

    private static PluginImage Image(string? name, string? alias, int kind, string? columns) =>
        new(name ?? alias ?? "Image", alias ?? name ?? "Image", kind, Columns(columns));

    private static CustomApi DaxifApi(ITuple config)
    {
        var main = (ITuple)config[0]!;
        var extended = (ITuple)config[1]!;
        var name = Text(main[0]) ?? throw new InputException("the custom API has no name.");
        return new CustomApi
        {
            UniqueName = name,
            Name = name,
            DisplayName = name,
            IsFunction = Flag(main[1]),
            EnabledForWorkflow = Number(main[2]) == 1,
            AllowedStepType = Number(main[3]),
            BindingType = Number(main[4]),
            BoundTable = Text(main[5]),
            Owner = Id(extended[1]),
            IsCustomizable = Flag(extended[3]),
            IsPrivate = Flag(extended[4]),
            ExecutePrivilege = Text(extended[5]),
            Description = Description(extended[6]),
            RequestParameters = [.. Items(config[2]).Cast<ITuple>().Select(p =>
                Parameter(Text(p[0]), Text(p[1]), Text(p[2]), null, Number(p[6]), Text(p[5]), Flag(p[4]), Flag(p[3])))],
            ResponseProperties = [.. Items(config[3]).Cast<ITuple>().Select(p =>
                Parameter(Text(p[0]), Text(p[1]), Text(p[2]), null, Number(p[5]), Text(p[4]), isOptional: false, Flag(p[3])))],
        };
    }

    private static CustomApi CoreApi(object config)
    {
        var uniqueName = Text(Property(config, "UniqueName")) ?? throw new InputException("the custom API has no unique name.");
        var name = Text(Property(config, "Name")) ?? uniqueName;
        return new CustomApi
        {
            UniqueName = uniqueName,
            Name = name,
            DisplayName = Text(Property(config, "DisplayName")) ?? name,
            Description = Description(Property(config, "Description")),
            IsFunction = Flag(Property(config, "IsFunction")),
            EnabledForWorkflow = Flag(Property(config, "EnabledForWorkflow")),
            AllowedStepType = Number(Property(config, "AllowedCustomProcessingStepType")),
            BindingType = Number(Property(config, "BindingType")),
            BoundTable = Text(Property(config, "BoundEntityLogicalName")),
            IsCustomizable = Flag(Property(config, "IsCustomizable")),
            IsPrivate = Flag(Property(config, "IsPrivate")),
            ExecutePrivilege = Text(Property(config, "ExecutePrivilegeName")),
            Owner = Id(Property(config, "OwnerId")),
            RequestParameters = [.. Items(Property(config, "RequestParameters")).Select(p => CoreParameter(p, Flag(Property(p, "IsOptional"))))],
            ResponseProperties = [.. Items(Property(config, "ResponseProperties")).Select(p => CoreParameter(p, isOptional: false))],
        };
    }

    private static CustomApiParameter CoreParameter(object config, bool isOptional) => Parameter(
        Text(Property(config, "Name")),
        Text(Property(config, "UniqueName")),
        Text(Property(config, "DisplayName")),
        Description(Property(config, "Description")),
        Number(Property(config, "Type")),
        Text(Property(config, "LogicalEntityName")),
        isOptional,
        Flag(Property(config, "IsCustomizable")));

    private static CustomApiParameter Parameter(
        string? name, string? uniqueName, string? displayName, string? description, int type, string? table, bool isOptional, bool isCustomizable)
    {
        var id = uniqueName ?? name ?? throw new InputException("a parameter of the custom API has no name.");
        return new(id, name ?? id, displayName ?? name ?? id, description, type, table, isOptional, isCustomizable);
    }

    private static object? Property(object instance, string name)
    {
        var type = instance.GetType();
        var property = type.GetProperty(name)
            ?? type.GetInterfaces().Select(i => i.GetProperty(name)).FirstOrDefault(p => p is not null)
            ?? throw new InputException($"the registration has no property '{name}'; dv does not know this version of XrmPluginCore.");
        return property.GetValue(instance);
    }

    private static IEnumerable<object> Items(object? value) => (value as IEnumerable)?.Cast<object>() ?? [];

    private static string? Text(object? value) => value?.ToString()?.Trim() is { Length: > 0 } text ? text : null;

    private static int Number(object? value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static bool Flag(object? value) => value is true;

    private static Guid? Id(object? value) => Guid.TryParse(value?.ToString(), out var id) && id != Guid.Empty ? id : null;

    // Daxif's base class fills in this word when a plugin declares no description
    private static string? Description(object? value) =>
        Text(value) is { } text && !text.Equals("description", StringComparison.OrdinalIgnoreCase) ? text : null;

    private static string[] Columns(string? list) =>
        list?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private static string Describe(Exception exception)
    {
        while (exception is TargetInvocationException or TypeInitializationException && exception.InnerException is { } inner)
        {
            exception = inner;
        }

        return exception is InputException ? exception.Message : $"{exception.GetType().Name}: {exception.Message}";
    }
}
