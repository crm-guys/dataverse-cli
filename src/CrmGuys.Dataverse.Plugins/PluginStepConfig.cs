using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>
/// The settings of a registered step. Without further settings it runs synchronously on the server,
/// with order 1 and as the calling user.
/// </summary>
/// <typeparam name="T">The class of the table.</typeparam>
public sealed class PluginStepConfig<T> : IPluginStepConfig
    where T : Entity
{
    private readonly string _message;
    private readonly string _logicalName;
    private readonly ExecutionStage _executionStage;
    private readonly List<string> _filteredAttributes = [];
    private readonly List<ImageConfig> _images = [];
    private ExecutionMode _executionMode = ExecutionMode.Synchronous;
    private Deployment _deployment = Deployment.ServerOnly;
    private int _executionOrder = 1;
    private string? _name;
    private Guid _userContext;

    internal PluginStepConfig(string message, ExecutionStage executionStage, string? logicalName)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("A step needs the name of a message.", nameof(message));
        }

        _message = message;
        _executionStage = executionStage;
        _logicalName = logicalName ?? string.Empty;
    }

    string IPluginStepConfig.Message => _message;

    string IPluginStepConfig.LogicalName => _logicalName;

    ExecutionStage IPluginStepConfig.ExecutionStage => _executionStage;

    ExecutionMode IPluginStepConfig.ExecutionMode => _executionMode;

    Deployment IPluginStepConfig.Deployment => _deployment;

    int IPluginStepConfig.ExecutionOrder => _executionOrder;

    string? IPluginStepConfig.Name => _name;

    string? IPluginStepConfig.FilteredAttributes => Join(_filteredAttributes);

    Guid IPluginStepConfig.UserContext => _userContext;

    IEnumerable<ImageConfig> IPluginStepConfig.Images => _images;

    /// <summary>Sets where the step runs.</summary>
    /// <param name="deployment">The deployment.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> SetDeployment(Deployment deployment)
    {
        _deployment = deployment;
        return this;
    }

    /// <summary>Sets whether the step runs synchronously.</summary>
    /// <param name="executionMode">The mode.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> SetExecutionMode(ExecutionMode executionMode)
    {
        _executionMode = executionMode;
        return this;
    }

    /// <summary>Sets the name of the step. <c>dv</c> names steps itself and ignores it.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> SetName(string name)
    {
        _name = name;
        return this;
    }

    /// <summary>Sets the position among the steps of the same event and stage.</summary>
    /// <param name="executionOrder">The position; lower ones run first.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> SetExecutionOrder(int executionOrder)
    {
        _executionOrder = executionOrder;
        return this;
    }

    /// <summary>Sets the user the step runs as.</summary>
    /// <param name="userContext">The ID of the user; an empty one means the calling user.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> SetUserContext(Guid userContext)
    {
        _userContext = userContext;
        return this;
    }

    /// <summary>Limits an update step to changes of these columns.</summary>
    /// <param name="lambdas">The columns, for example <c>x => x.Name</c>.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddFilteredAttributes(params Expression<Func<T, object?>>[] lambdas) =>
        AddFilteredAttributes(ColumnNames(lambdas));

    /// <summary>Limits an update step to changes of these columns.</summary>
    /// <param name="attributeNames">The logical names of the columns.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddFilteredAttributes(params string[] attributeNames)
    {
        _filteredAttributes.AddRange(attributeNames ?? throw new ArgumentNullException(nameof(attributeNames)));
        return this;
    }

    /// <summary>Adds an image with every column, named after its type.</summary>
    /// <param name="imageType">When the image is taken.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(ImageType imageType) => AddImage(imageType, Array.Empty<string>());

    /// <summary>Adds an image named after its type.</summary>
    /// <param name="imageType">When the image is taken.</param>
    /// <param name="attributes">The columns, for example <c>x => x.Name</c>.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(ImageType imageType, params Expression<Func<T, object?>>[] attributes) =>
        AddImage(imageType, ColumnNames(attributes));

    /// <summary>Adds an image named after its type.</summary>
    /// <param name="imageType">When the image is taken.</param>
    /// <param name="attributeNames">The logical names of the columns; none means every column.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(ImageType imageType, params string[] attributeNames) =>
        AddImage(imageType.ToString(), imageType.ToString(), imageType, attributeNames);

    /// <summary>Adds an image with every column.</summary>
    /// <param name="name">The name of the image.</param>
    /// <param name="entityAlias">The name the handler finds the image under.</param>
    /// <param name="imageType">When the image is taken.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(string name, string entityAlias, ImageType imageType) =>
        AddImage(name, entityAlias, imageType, Array.Empty<string>());

    /// <summary>Adds an image.</summary>
    /// <param name="name">The name of the image.</param>
    /// <param name="entityAlias">The name the handler finds the image under.</param>
    /// <param name="imageType">When the image is taken.</param>
    /// <param name="attributes">The columns, for example <c>x => x.Name</c>.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(string name, string entityAlias, ImageType imageType, params Expression<Func<T, object?>>[] attributes) =>
        AddImage(name, entityAlias, imageType, ColumnNames(attributes));

    /// <summary>Adds an image.</summary>
    /// <param name="name">The name of the image.</param>
    /// <param name="entityAlias">The name the handler finds the image under.</param>
    /// <param name="imageType">When the image is taken.</param>
    /// <param name="attributeNames">The logical names of the columns; none means every column.</param>
    /// <returns>The step.</returns>
    public PluginStepConfig<T> AddImage(string name, string entityAlias, ImageType imageType, params string[] attributeNames)
    {
        _images.Add(Tuple.Create(name, entityAlias, (int)imageType, Join(attributeNames ?? throw new ArgumentNullException(nameof(attributeNames)))));
        return this;
    }

    private static string? Join(IReadOnlyCollection<string> columns) =>
        columns.Count == 0 ? null : string.Join(",", columns.Select(c => c.Trim().ToLowerInvariant()));

    private static string[] ColumnNames(Expression<Func<T, object?>>[] lambdas) =>
        [.. (lambdas ?? throw new ArgumentNullException(nameof(lambdas))).Select(ColumnName)];

    private static string ColumnName(Expression<Func<T, object?>> lambda)
    {
        // a value type is converted to object, so its property is one level deeper
        var body = lambda.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : lambda.Body;
        return body is MemberExpression { Member: var member }
            ? member.GetCustomAttribute<AttributeLogicalNameAttribute>()?.LogicalName ?? member.Name
            : throw new ArgumentException($"'{lambda}' is not a column. Use an expression such as x => x.Name.", nameof(lambda));
    }
}
