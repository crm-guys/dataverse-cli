using CrmGuys.Dataverse.Core.Profiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>Registers authentication.</summary>
public static class AuthenticationServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="AuthenticationService"/>, <see cref="ConnectionTargetResolver"/> and
    /// <see cref="TenantDiscovery"/> and <see cref="ServiceConnectionTokens"/> with their HTTP clients, and MSAL as the <see cref="IIdentityPlatform"/>
    /// unless one is registered already. Needs <see cref="ProfileStore"/>, <see cref="ProfileResolver"/>
    /// and <see cref="EnvironmentVariables"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The builder of the HTTP client of tenant discovery, for example to replace its primary handler.</returns>
    public static IHttpClientBuilder AddDataverseAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IIdentityPlatform, MsalIdentityPlatform>();
        services.TryAddSingleton<TenantDiscovery>();
        services.TryAddSingleton<ServiceConnectionTokens>();
        services.TryAddSingleton<AuthenticationService>();
        services.TryAddSingleton<ConnectionTargetResolver>();
        services.AddHttpClient(ServiceConnectionTokens.HttpClientName)
            .ConfigureHttpClient(http => http.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false });
        return services.AddHttpClient(TenantDiscovery.HttpClientName)
            .ConfigureHttpClient(http => http.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
    }
}
