using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CrmGuys.Dataverse.Core.Tests.Support;

/// <summary>A Web API client wired as in production, over a fake handler, credential and clock.</summary>
public sealed class WebApiHarness : IDisposable
{
    public static readonly EnvironmentUrl Contoso = EnvironmentUrl.Parse("https://contoso.crm4.dynamics.com");

    private readonly TempDirectory _temp = new();
    private readonly List<ServiceProvider> _providers = [];

    public WebApiHarness()
    {
        Home = new DvHome(_temp.Combine("home"));
    }

    public DvHome Home { get; }

    public FakeHttpHandler Handler { get; private set; } = new();

    public FakeTokenCredential Credential { get; } = new();

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Creates a client as a new dv run would: new services, the same home.</summary>
    public DataverseClient CreateClient(string? affinityScope = "dev", FakeHttpHandler? handler = null, string? readOnlyProfile = null)
    {
        Handler = handler ?? Handler;
        Handler.Clock = Time;
        var current = Handler;
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(Time);
        services.AddDataverseWebApi(Home, o => o.RetryDelay = TimeSpan.FromSeconds(1))
            .ConfigurePrimaryHttpMessageHandler(() => current);
        var provider = services.BuildServiceProvider();
        _providers.Add(provider);
        return provider.GetRequiredService<DataverseClientFactory>()
            .Create(new DataverseConnection(Contoso, Credential, affinityScope) { ReadOnlyProfile = readOnlyProfile });
    }

    /// <summary>Runs a request while moving the fake clock forward until it completes.</summary>
    public async Task<T> RunAsync<T>(Func<Task<T>> request, TimeSpan? step = null)
    {
        var task = request();
        for (var i = 0; i < 10_000 && !task.IsCompleted; i++)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
            Time.Advance(step ?? TimeSpan.FromSeconds(1));
        }

        return await task;
    }

    public void Dispose()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _temp.Dispose();
    }
}
