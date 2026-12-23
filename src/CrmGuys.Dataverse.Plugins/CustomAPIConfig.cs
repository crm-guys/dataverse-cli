using System;
using System.Collections.Generic;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>
/// The settings of a registered custom API. Without further settings it is a public action that is
/// bound to nothing and allows no steps.
/// </summary>
public sealed class CustomAPIConfig
{
    private readonly string _name;
    private readonly List<RequestParameterConfig> _requestParameters = [];
    private readonly List<ResponsePropertyConfig> _responseProperties = [];
    private bool _isFunction;
    private bool _isPrivate;
    private bool _isCustomizable;
    private bool _enabledForWorkflow;
    private AllowedCustomProcessingStepType _allowedStepType;
    private BindingType _bindingType;
    private string? _boundTable;
    private string? _executePrivilege;
    private string? _description;
    private Guid? _ownerId;
    private OwnerType? _ownerType;

    internal CustomAPIConfig(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A custom API needs a unique name.", nameof(name));
        }

        _name = name;
    }

    /// <summary>Makes the API a function, which is called with GET and needs a response property.</summary>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig MakeFunction()
    {
        _isFunction = true;
        return this;
    }

    /// <summary>Hides the API from the metadata of the environment.</summary>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig MakePrivate()
    {
        _isPrivate = true;
        return this;
    }

    /// <summary>Lets workflows call the API.</summary>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig EnableForWorkFlow()
    {
        _enabledForWorkflow = true;
        return this;
    }

    /// <summary>Lets the API be customized where it is installed as managed.</summary>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig EnableCustomization()
    {
        _isCustomizable = true;
        return this;
    }

    /// <summary>Sets which steps other plugins can register on the API.</summary>
    /// <param name="type">The kind of steps.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig AllowCustomProcessingStep(AllowedCustomProcessingStepType type)
    {
        _allowedStepType = type;
        return this;
    }

    /// <summary>Binds the API to a table.</summary>
    /// <typeparam name="T">The class of the table.</typeparam>
    /// <param name="bindingType">Whether it is bound to one record or a collection.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig Bind<T>(BindingType bindingType)
        where T : Entity =>
        Bind(Activator.CreateInstance<T>().LogicalName, bindingType);

    /// <summary>Binds the API to a table.</summary>
    /// <param name="logicalName">The logical name of the table.</param>
    /// <param name="bindingType">Whether it is bound to one record or a collection.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig Bind(string logicalName, BindingType bindingType)
    {
        _boundTable = logicalName;
        _bindingType = bindingType;
        return this;
    }

    /// <summary>Sets the description.</summary>
    /// <param name="description">The text.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig SetDescription(string description)
    {
        _description = description;
        return this;
    }

    /// <summary>Sets the privilege a user needs to call the API.</summary>
    /// <param name="privilegeName">The name of the privilege, for example <c>prvReadAccount</c>.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig WithExecutePrivilegeName(string privilegeName)
    {
        _executePrivilege = privilegeName;
        return this;
    }

    /// <summary>Sets the owner.</summary>
    /// <param name="ownerId">The ID of the user or team.</param>
    /// <param name="ownerType">Whether it is a user or a team.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig SetOwner(Guid ownerId, OwnerType ownerType)
    {
        _ownerId = ownerId;
        _ownerType = ownerType;
        return this;
    }

    /// <summary>Adds a request parameter.</summary>
    /// <param name="uniqueName">The name in <c>InputParameters</c>.</param>
    /// <param name="type">The type of the value.</param>
    /// <param name="displayName">The display name; without it, the unique name.</param>
    /// <param name="isOptional">Whether callers can leave it out.</param>
    /// <param name="isCustomizable">Whether it can be customized where it is installed as managed.</param>
    /// <param name="logicalEntityName">The table, for a record or a reference to one.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig AddRequestParameter(
        string uniqueName, CustomApiParameterType type, string? displayName = null, bool isOptional = false, bool isCustomizable = false, string? logicalEntityName = null)
    {
        _requestParameters.Add(Tuple.Create(uniqueName, uniqueName, displayName ?? uniqueName, isCustomizable, isOptional, logicalEntityName, (int)type));
        return this;
    }

    /// <summary>Adds a response property.</summary>
    /// <param name="uniqueName">The name in <c>OutputParameters</c>.</param>
    /// <param name="type">The type of the value.</param>
    /// <param name="displayName">The display name; without it, the unique name.</param>
    /// <param name="isCustomizable">Whether it can be customized where it is installed as managed.</param>
    /// <param name="logicalEntityName">The table, for a record or a reference to one.</param>
    /// <returns>The custom API.</returns>
    public CustomAPIConfig AddResponseProperty(
        string uniqueName, CustomApiParameterType type, string? displayName = null, bool isCustomizable = false, string? logicalEntityName = null)
    {
        _responseProperties.Add(Tuple.Create(uniqueName, uniqueName, displayName ?? uniqueName, isCustomizable, logicalEntityName, (int)type));
        return this;
    }

    internal Tuple<MainConfig, ExtendedConfig, IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> ToDaxif(string className) =>
        Tuple.Create(
            Tuple.Create(_name, _isFunction, _enabledForWorkflow ? 1 : 0, (int)_allowedStepType, (int)_bindingType, _boundTable),
            Tuple.Create(className, _ownerId?.ToString(), _ownerType?.ToString(), _isCustomizable, _isPrivate, _executePrivilege, _description),
            (IEnumerable<RequestParameterConfig>)_requestParameters,
            (IEnumerable<ResponsePropertyConfig>)_responseProperties);
}
