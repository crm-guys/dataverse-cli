using System;
using System.Globalization;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.PluginTelemetry;

namespace CrmGuys.Dataverse.Plugins;

/// <summary>The services of one plugin execution. Derive from it to add your own.</summary>
public class LocalPluginContext : ITracingService
{
    /// <summary>Gets the services from Dataverse.</summary>
    /// <param name="serviceProvider">The services Dataverse passes to the plugin.</param>
    public LocalPluginContext(IServiceProvider serviceProvider)
    {
        ServiceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        PluginExecutionContext = Required<IPluginExecutionContext>(serviceProvider);
        Logger = Optional<ILogger>(serviceProvider);
        TracingService = new LoggingTracingService(Required<ITracingService>(serviceProvider), Logger);
        ServiceEndpointNotificationService = Optional<IServiceEndpointNotificationService>(serviceProvider);

        var factory = Required<IOrganizationServiceFactory>(serviceProvider);
        OrganizationService = factory.CreateOrganizationService(PluginExecutionContext.UserId);
        InitiatingUserService = factory.CreateOrganizationService(PluginExecutionContext.InitiatingUserId);
        OrganizationAdminService = factory.CreateOrganizationService(null);
    }

    /// <summary>The services Dataverse passes to the plugin.</summary>
    public IServiceProvider ServiceProvider { get; }

    /// <summary>The message, its parameters and the images.</summary>
    public IPluginExecutionContext PluginExecutionContext { get; }

    /// <summary>Dataverse as the user the step runs as.</summary>
    public IOrganizationService OrganizationService { get; }

    /// <summary>Dataverse as the user who caused the event, also when the step runs as someone else.</summary>
    public IOrganizationService InitiatingUserService { get; }

    /// <summary>Dataverse as the system user, who has every privilege.</summary>
    public IOrganizationService OrganizationAdminService { get; }

    /// <summary>Writes to the plugin trace log and to <see cref="Logger"/>.</summary>
    public ITracingService TracingService { get; }

    /// <summary>The Application Insights logger, or null where there is none, for example in unit tests.</summary>
    public ILogger? Logger { get; }

    /// <summary>Sends the execution context to a service endpoint, or null where there is none.</summary>
    public IServiceEndpointNotificationService? ServiceEndpointNotificationService { get; }

    /// <summary>The full name of the plugin class.</summary>
    public string ChildClassName { get; internal set; } = string.Empty;

    /// <summary>Writes a message with the time to the trace log.</summary>
    /// <param name="message">The message; an empty one is left out.</param>
    /// <param name="shouldAppendMetaInfo">Whether to add the correlation ID and the user who caused the event.</param>
    public void Trace(string message, bool shouldAppendMetaInfo = false)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var text = string.Format(CultureInfo.InvariantCulture, "{0:o}| {1}", DateTime.UtcNow, message);
        if (shouldAppendMetaInfo)
        {
            text += $", Correlation Id: {PluginExecutionContext.CorrelationId}, Initiating User: {PluginExecutionContext.InitiatingUserId}";
        }

        // passed as an argument, because braces in the text are no placeholders
        TracingService.Trace("{0}", text);
    }

    /// <summary>Writes a formatted message with the time to the trace log.</summary>
    /// <param name="format">The message with placeholders.</param>
    /// <param name="args">The values.</param>
    public void Trace(string format, params object[] args) =>
        Trace(args is { Length: > 0 } ? string.Format(CultureInfo.InvariantCulture, format, args) : format);

    private static T? Optional<T>(IServiceProvider services)
        where T : class =>
        services.GetService(typeof(T)) as T;

    private static T Required<T>(IServiceProvider services)
        where T : class =>
        Optional<T>(services) ?? throw new InvalidPluginExecutionException($"The service {typeof(T).Name} is missing.");

    private sealed class LoggingTracingService(ITracingService tracing, ILogger? logger) : ITracingService
    {
        public void Trace(string format, params object[] args)
        {
            tracing.Trace(format, args);
            logger?.LogInformation(format, args);
        }
    }
}
