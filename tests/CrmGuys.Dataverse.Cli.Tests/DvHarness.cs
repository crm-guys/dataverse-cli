using System.CommandLine;
using System.Text.Json;
using Azure.Core;
using CrmGuys.Dataverse.Cli.Credentials;
using CrmGuys.Dataverse.Core;
using CrmGuys.Dataverse.Core.Profiles;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>
/// Runs dv in-process against a temporary home and working directory, with a fake credential and
/// a fake HTTP handler, so no test signs in or reaches an environment.
/// </summary>
internal sealed class DvHarness : IDisposable
{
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

    public FakeCredentialProvider Credentials { get; } = new();

    public async Task<DvResult> RunAsync(params string[] args)
    {
        var settings = new CliSettings(Home, WorkingDirectory, name => EnvironmentVariables.GetValueOrDefault(name));
        await using var services = CliServices.Build(settings, s =>
        {
            s.AddSingleton<ICredentialProvider>(Credentials);
            s.AddHttpClient(DataverseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Http);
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

internal sealed class FakeCredentialProvider : ICredentialProvider
{
    public FakeTokenCredential Credential { get; } = new();

    public Exception? Failure { get; set; }

    public List<string> Forgotten { get; } = [];

    public Task<TokenCredential> GetCredentialAsync(Profile profile, Action<string> notice, CancellationToken cancellationToken) =>
        Failure is null ? Task.FromResult<TokenCredential>(Credential) : Task.FromException<TokenCredential>(Failure);

    public void Forget(string profileName) => Forgotten.Add(profileName);
}
