using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>
/// Base class for plugins. A derived class registers its steps in the constructor, with
/// <see cref="RegisterPluginStep{T}(EventOperation, ExecutionStage, Action{LocalPluginContext})"/>.
/// </summary>
public abstract class Plugin : PluginBase
{
    private readonly List<Step> _steps = [];

    /// <summary>Creates the plugin.</summary>
    protected Plugin()
        : base(null)
    {
    }

    /// <summary>Creates the plugin, as base classes in Daxif's format do.</summary>
    /// <param name="childClassName">The plugin class.</param>
    protected Plugin(Type childClassName)
        : base(childClassName ?? throw new ArgumentNullException(nameof(childClassName)))
    {
    }

    /// <summary>
    /// Returns the registered steps in Daxif's format. Deployment tools and XrmMockup find this method
    /// by its name.
    /// </summary>
    /// <returns>The steps with their images.</returns>
    public IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageConfig>>> PluginProcessingStepConfigs() =>
        _steps.Select(s => Tuple.Create(
            Tuple.Create(ChildClassName, (int)s.Config.ExecutionStage, s.Config.Message, s.Config.LogicalName),
            Tuple.Create(
                (int)s.Config.Deployment,
                (int)s.Config.ExecutionMode,
                s.Config.Name,
                s.Config.ExecutionOrder,
                s.Config.FilteredAttributes,
                s.Config.UserContext.ToString()),
            s.Config.Images));

    /// <summary>Registers a step for a table.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="eventOperation">The message.</param>
    /// <param name="executionStage">The stage.</param>
    /// <param name="action">The handler.</param>
    /// <returns>The step, for its other settings.</returns>
    protected PluginStepConfig<T> RegisterPluginStep<T>(
        EventOperation eventOperation, ExecutionStage executionStage, Action<LocalPluginContext> action)
        where T : Entity =>
        RegisterPluginStep<T>(eventOperation.ToString(), executionStage, action);

    /// <summary>Registers a step for a table and a message that is not in <see cref="EventOperation"/>.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="message">The name of the message, for example of a custom action.</param>
    /// <param name="executionStage">The stage.</param>
    /// <param name="action">The handler.</param>
    /// <returns>The step, for its other settings.</returns>
    protected PluginStepConfig<T> RegisterPluginStep<T>(
        string message, ExecutionStage executionStage, Action<LocalPluginContext> action)
        where T : Entity =>
        Add(new PluginStepConfig<T>(message, executionStage, Activator.CreateInstance<T>().LogicalName), action);

    /// <summary>Registers a step by the name of its table, or for every table.</summary>
    /// <param name="eventOperation">The message.</param>
    /// <param name="executionStage">The stage.</param>
    /// <param name="action">The handler.</param>
    /// <param name="logicalName">The logical name of the table; without it, the step applies to every table.</param>
    /// <returns>The step, for its other settings.</returns>
    protected PluginStepConfig<Entity> RegisterPluginStep(
        EventOperation eventOperation, ExecutionStage executionStage, Action<LocalPluginContext> action, string? logicalName = null) =>
        RegisterPluginStep(eventOperation.ToString(), executionStage, action, logicalName);

    /// <summary>Registers a step for a message that is not in <see cref="EventOperation"/>.</summary>
    /// <param name="message">The name of the message, for example of a custom action.</param>
    /// <param name="executionStage">The stage.</param>
    /// <param name="action">The handler.</param>
    /// <param name="logicalName">The logical name of the table; without it, the step applies to every table.</param>
    /// <returns>The step, for its other settings.</returns>
    protected PluginStepConfig<Entity> RegisterPluginStep(
        string message, ExecutionStage executionStage, Action<LocalPluginContext> action, string? logicalName = null) =>
        Add(new PluginStepConfig<Entity>(message, executionStage, logicalName), action);

    /// <summary>Gets an image of the record.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="context">The context of this execution.</param>
    /// <param name="imageType">Whether to look in the images from before or after the operation.</param>
    /// <param name="name">The name the image is registered with.</param>
    /// <returns>The image, or null when there is none with this name.</returns>
    protected static T? GetImage<T>(LocalPluginContext context, ImageType imageType, string name)
        where T : Entity
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        var images = imageType switch
        {
            ImageType.PreImage => context.PluginExecutionContext.PreEntityImages,
            ImageType.PostImage => context.PluginExecutionContext.PostEntityImages,
            _ => throw new ArgumentOutOfRangeException(nameof(imageType), imageType, "Use PreImage or PostImage."),
        };
        return images is not null && images.TryGetValue(name, out var image) ? image.ToEntity<T>() : null;
    }

    /// <summary>Gets the image that is registered with the name of its type.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="context">The context of this execution.</param>
    /// <param name="imageType">Whether to look in the images from before or after the operation.</param>
    /// <returns>The image, or null when there is none.</returns>
    protected static T? GetImage<T>(LocalPluginContext context, ImageType imageType)
        where T : Entity =>
        GetImage<T>(context, imageType, imageType.ToString());

    /// <summary>Gets an image from before the operation.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="context">The context of this execution.</param>
    /// <param name="name">The name the image is registered with.</param>
    /// <returns>The image, or null when there is none with this name.</returns>
    protected static T? GetPreImage<T>(LocalPluginContext context, string name = nameof(ImageType.PreImage))
        where T : Entity =>
        GetImage<T>(context, ImageType.PreImage, name);

    /// <summary>Gets an image from after the operation.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="context">The context of this execution.</param>
    /// <param name="name">The name the image is registered with.</param>
    /// <returns>The image, or null when there is none with this name.</returns>
    protected static T? GetPostImage<T>(LocalPluginContext context, string name = nameof(ImageType.PostImage))
        where T : Entity =>
        GetImage<T>(context, ImageType.PostImage, name);

    private protected override Action<LocalPluginContext>? FindHandler(IPluginExecutionContext context)
    {
        var matches = _steps
            .Where(s => (int)s.Config.ExecutionStage == context.Stage
                && s.Config.Message == context.MessageName
                && (s.Config.LogicalName.Length == 0 || s.Config.LogicalName == context.PrimaryEntityName))
            .ToList();

        // The mode only chooses between two steps for the same event. It is no condition, because
        // contexts made for unit tests often leave it out.
        return matches.Find(s => (int)s.Config.ExecutionMode == context.Mode)?.Handler ?? matches.FirstOrDefault()?.Handler;
    }

    private PluginStepConfig<T> Add<T>(PluginStepConfig<T> config, Action<LocalPluginContext> action)
        where T : Entity
    {
        _steps.Add(new Step(config, action ?? throw new ArgumentNullException(nameof(action))));
        return config;
    }

    // a class, because value tuples need an assembly that .NET Framework 4.6.2 does not have
    private sealed class Step(IPluginStepConfig config, Action<LocalPluginContext> handler)
    {
        public IPluginStepConfig Config { get; } = config;

        public Action<LocalPluginContext> Handler { get; } = handler;
    }
}
