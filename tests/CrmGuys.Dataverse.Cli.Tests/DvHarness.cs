using System.CommandLine;
using System.Text.Json;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Authentication;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>
/// Runs dv in-process against a temporary home and working directory, with a fake identity
/// platform and a fake HTTP handler, so no test opens a browser or reaches an environment.
/// </summary>
internal sealed class DvHarness : IDisposable
{
    public const string Tenant = "22222222-2222-2222-2222-222222222222";

    private readonly string _root;

    public DvHarness()
    {
        _root = Path.Combine(Path.GetTempPath(), "dv-cli-tests", Guid.NewGuid().ToString("N"));
        Home = new DvHome(Path.Combine(_root, "home"));
        WorkingDirectory = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
    }

    public DvHome Home { get; }

    public string WorkingDirectory { get; set; }

    public Dictionary<string, string> EnvironmentVariables { get; } = [];

    public FakeHttpHandler Http { get; } = new();

    public FakeIdentityPlatform Identity { get; } = new();

    public FakePrompter Prompter { get; } = new();

    public async Task<DvResult> RunAsync(params string[] args)
    {
        var settings = new CliSettings(Home, WorkingDirectory, name => EnvironmentVariables.GetValueOrDefault(name));
        await using var services = CliServices.Build(settings, s =>
        {
            s.AddSingleton<IIdentityPlatform>(Identity);
            s.AddSingleton<IPrompter>(Prompter);
            s.AddHttpClient(DataverseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Http);
            s.AddHttpClient(ServiceConnectionTokens.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Http);
            s.AddHttpClient(TenantDiscovery.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Http);
        });
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await CliApp.RunAsync(
            args,
            services,
            new InvocationConfiguration { Output = output, Error = error },
            TestContext.Current.CancellationToken);
        return new DvResult(exitCode, output.ToString(), error.ToString());
    }

    public async Task<DvResult> RunOkAsync(params string[] args)
    {
        var result = await RunAsync(args);
        Assert.True(result.ExitCode == 0, $"dv {string.Join(' ', args)} exited with {result.ExitCode}: {result.Error}");
        return result;
    }

    /// <summary>Signs a profile in interactively with the SDK sample's app, without asking the environment for its tenant.</summary>
    public Task<DvResult> SignInAsync(string profile = "dev") =>
        RunOkAsync("auth", "login", "--profile", profile, "--client-id", "sdk-sample", "--tenant", Tenant);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

internal sealed record DvResult(int ExitCode, string Output, string Error)
{
    /// <summary>Parses standard output as exactly one JSON document.</summary>
    public JsonElement Json()
    {
        using var document = JsonDocument.Parse(Output);
        return document.RootElement.Clone();
    }
}
