using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace CrmGuys.Dataverse.Cli;

/// <summary>Composes the services the commands use.</summary>
internal static class CliServices
{
    /// <summary>Builds the service provider for one <c>dv</c> run.</summary>
    /// <param name="settings">What the run takes from its process.</param>
    /// <param name="configure">Changes registrations after the defaults, for example to replace them in tests.</param>
    /// <returns>The service provider; the caller disposes it.</returns>
    internal static ServiceProvider Build(CliSettings settings, Action<IServiceCollection>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var services = new ServiceCollection();
        services.AddSingleton(settings);
        services.AddSingleton(settings.Home);
        services.AddSingleton<ProfileStore>();
        services.AddSingleton<ProfileResolver>();
        services.AddSingleton(new EnvironmentVariables(settings.GetEnvironmentVariable));
        services.AddSingleton<IPrompter, ConsolePrompter>();
        services.AddDataverseWebApi(settings.Home);
        services.AddDataverseAuthentication();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
