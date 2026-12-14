using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>Registers the Web API client.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="DataverseClientFactory"/> with its HTTP client: retries as described by
    /// <see cref="DataverseClientOptions"/>, an access token on every attempt, and server affinity
    /// kept in the dv home.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="home">The dv home that keeps server affinity.</param>
    /// <param name="configure">Changes the retry and timeout settings.</param>
    /// <returns>The builder of the HTTP client, for example to replace its primary handler.</returns>
    public static IHttpClientBuilder AddDataverseWebApi(
        this IServiceCollection services,
        DvHome home,
        Action<DataverseClientOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(home);

        var options = services.AddOptions<DataverseClientOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddSingleton(home);
        services.TryAddSingleton<AffinityStore>();
        services.TryAddSingleton<DataverseClientFactory>();
        services.TryAddTransient<BearerTokenHandler>();
        services.TryAddTransient<AffinityCookieHandler>();

        var builder = services.AddHttpClient(DataverseClientFactory.HttpClientName)
            // retries wait out Retry-After, which can exceed any fixed client timeout; each attempt has its own
            .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan)
            // affinity cookies are kept by AffinityCookieHandler; a cookie container would send a second copy
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
        builder.AddResilienceHandler("dataverse", (pipeline, context) =>
            DataverseResilience.Configure(pipeline, context.ServiceProvider.GetRequiredService<IOptions<DataverseClientOptions>>().Value));
        builder.AddHttpMessageHandler<BearerTokenHandler>();
        builder.AddHttpMessageHandler<AffinityCookieHandler>();
        return builder;
    }
}
