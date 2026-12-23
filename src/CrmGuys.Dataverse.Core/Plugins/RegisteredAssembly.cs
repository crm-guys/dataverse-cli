namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>A plugin assembly as it is registered in an environment.</summary>
/// <param name="Id">The assembly ID.</param>
/// <param name="Name">The assembly name.</param>
/// <param name="Version">The registered version.</param>
/// <param name="IsManaged">Whether the assembly belongs to a managed solution.</param>
/// <param name="Types">The registered classes.</param>
/// <param name="Steps">The steps, without those Dataverse creates for custom APIs.</param>
/// <param name="CustomApis">The custom APIs the assembly implements.</param>
public sealed record RegisteredAssembly(
    Guid Id,
    string Name,
    string Version,
    bool IsManaged,
    IReadOnlyList<RegisteredType> Types,
    IReadOnlyList<RegisteredStep> Steps,
    IReadOnlyList<RegisteredCustomApi> CustomApis)
{
    /// <summary>Gets the registered bytes of the assembly.</summary>
    internal ReadOnlyMemory<byte> Content { get; init; }

    /// <summary>Gets a value indicating whether the assembly was deployed as part of a plugin package.</summary>
    internal bool IsInPackage { get; init; }
}

/// <summary>A registered plugin class.</summary>
/// <param name="Id">The plugin type ID.</param>
/// <param name="Name">The full name of the class.</param>
public sealed record RegisteredType(Guid Id, string Name);

/// <summary>A registered step.</summary>
/// <param name="Id">The step ID.</param>
/// <param name="IsManaged">Whether the step belongs to a managed solution.</param>
/// <param name="IsEnabled">Whether Dataverse runs the step.</param>
/// <param name="Step">What is registered; its images are in <paramref name="Images"/>.</param>
/// <param name="Images">The images.</param>
public sealed record RegisteredStep(Guid Id, bool IsManaged, bool IsEnabled, PluginStep Step, IReadOnlyList<RegisteredImage> Images);

/// <summary>A registered image.</summary>
/// <param name="Id">The image ID.</param>
/// <param name="Image">What is registered.</param>
public sealed record RegisteredImage(Guid Id, PluginImage Image);

/// <summary>A registered custom API.</summary>
/// <param name="Id">The custom API ID.</param>
/// <param name="IsManaged">Whether the API belongs to a managed solution.</param>
/// <param name="TypeId">The plugin type that implements the API, if any.</param>
/// <param name="TypeName">The full name of that class, if any.</param>
/// <param name="Api">What is registered; its parameters are in the other properties.</param>
/// <param name="RequestParameters">The request parameters.</param>
/// <param name="ResponseProperties">The response properties.</param>
public sealed record RegisteredCustomApi(
    Guid Id,
    bool IsManaged,
    Guid? TypeId,
    string? TypeName,
    CustomApi Api,
    IReadOnlyList<RegisteredParameter> RequestParameters,
    IReadOnlyList<RegisteredParameter> ResponseProperties);

/// <summary>A registered request parameter or response property.</summary>
/// <param name="Id">The ID.</param>
/// <param name="Parameter">What is registered.</param>
public sealed record RegisteredParameter(Guid Id, CustomApiParameter Parameter);
