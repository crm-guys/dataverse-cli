using System;
using System.Collections.Generic;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>
/// Base class for the implementation of a custom API. A derived class registers the API in the
/// constructor, with <see cref="RegisterCustomAPI"/>.
/// </summary>
public abstract class CustomAPI : PluginBase
{
    private CustomAPIConfig? _config;
    private Action<LocalPluginContext>? _action;

    /// <summary>Creates the custom API.</summary>
    protected CustomAPI()
        : base(null)
    {
    }

    /// <summary>Creates the custom API, as base classes in Daxif's format do.</summary>
    /// <param name="childClassName">The class of the custom API.</param>
    protected CustomAPI(Type childClassName)
        : base(childClassName ?? throw new ArgumentNullException(nameof(childClassName)))
    {
    }

    /// <summary>
    /// Returns the registered custom API in Daxif's format. Deployment tools and XrmMockup find this
    /// method by its name.
    /// </summary>
    /// <returns>The custom API with its request parameters and response properties.</returns>
    /// <exception cref="InvalidOperationException">The class registers no custom API.</exception>
    public Tuple<MainConfig, ExtendedConfig, IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> GetCustomAPIConfig() =>
        (_config ?? throw new InvalidOperationException($"{ChildClassName} does not call RegisterCustomAPI in its constructor."))
        .ToDaxif(ChildClassName);

    /// <summary>Registers the custom API this class implements.</summary>
    /// <param name="name">The unique name, with the prefix of the publisher.</param>
    /// <param name="action">The handler. It reads <c>InputParameters</c> and sets <c>OutputParameters</c> of the execution context.</param>
    /// <returns>The custom API, for its other settings.</returns>
    /// <exception cref="InvalidOperationException">The class has registered a custom API already.</exception>
    protected CustomAPIConfig RegisterCustomAPI(string name, Action<LocalPluginContext> action)
    {
        if (_config is not null)
        {
            throw new InvalidOperationException($"{ChildClassName} can register only one custom API.");
        }

        _action = action ?? throw new ArgumentNullException(nameof(action));
        return _config = new CustomAPIConfig(name);
    }

    private protected override Action<LocalPluginContext>? FindHandler(IPluginExecutionContext context) => _action;
}
