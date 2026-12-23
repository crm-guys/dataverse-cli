using System;
using System.Globalization;
using Microsoft.Xrm.Sdk;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>
/// What <see cref="Plugin"/> and <see cref="CustomAPI"/> have in common: they create the context, find
/// the handler and call it. Dataverse keeps one instance for many executions, also at the same time,
/// so derived classes must not store anything about an execution in fields.
/// </summary>
public abstract class PluginBase : IPlugin
{
    private protected PluginBase(Type? childClass)
    {
        var type = childClass ?? GetType();
        ChildClassName = type.FullName ?? type.Name;
    }

    /// <summary>The full name of the plugin class.</summary>
    protected string ChildClassName { get; }

    /// <summary>Runs the handler that is registered for the current message.</summary>
    /// <param name="serviceProvider">The services Dataverse passes to the plugin.</param>
    public void Execute(IServiceProvider serviceProvider)
    {
        if (serviceProvider is null)
        {
            throw new ArgumentNullException(nameof(serviceProvider));
        }

        var context = CreateContext(serviceProvider);
        context.ChildClassName = ChildClassName;
        var execution = context.PluginExecutionContext;
        var step = string.Format(
            CultureInfo.InvariantCulture,
            "{0} for {1} of {2} ({3}) in stage {4}",
            ChildClassName,
            execution.MessageName,
            execution.PrimaryEntityName,
            execution.PrimaryEntityId,
            execution.Stage);

        var handler = FindHandler(execution);
        if (handler is null)
        {
            context.Trace("No handler: " + step);
            return;
        }

        context.Trace("Start: " + step, true);
        try
        {
            OnExecuting(context);
            handler(context);
            OnExecuted(context);
        }
        catch (Exception exception)
        {
            context.Trace("Exception: " + exception);
            OnException(context, exception);
            throw;
        }
        finally
        {
            context.Trace("End: " + ChildClassName);
        }
    }

    /// <summary>
    /// Creates the context that is passed to the handler. Override it to return a class derived from
    /// <see cref="LocalPluginContext"/>, for example with services of your own.
    /// </summary>
    /// <param name="serviceProvider">The services Dataverse passes to the plugin.</param>
    /// <returns>The context for this execution.</returns>
    protected virtual LocalPluginContext CreateContext(IServiceProvider serviceProvider) => new(serviceProvider);

    /// <summary>Called before the handler. An exception keeps the handler from running.</summary>
    /// <param name="context">The context of this execution.</param>
    protected virtual void OnExecuting(LocalPluginContext context)
    {
    }

    /// <summary>Called after the handler, unless it failed.</summary>
    /// <param name="context">The context of this execution.</param>
    protected virtual void OnExecuted(LocalPluginContext context)
    {
    }

    /// <summary>
    /// Called when the handler, <see cref="OnExecuting"/> or <see cref="OnExecuted"/> failed. The
    /// exception is thrown again afterwards; throw another one here to replace it.
    /// </summary>
    /// <param name="context">The context of this execution.</param>
    /// <param name="exception">What was thrown.</param>
    protected virtual void OnException(LocalPluginContext context, Exception exception)
    {
    }

    private protected abstract Action<LocalPluginContext>? FindHandler(IPluginExecutionContext context);
}
