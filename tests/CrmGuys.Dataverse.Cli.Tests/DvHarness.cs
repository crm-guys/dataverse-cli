using System.CommandLine;
using System.Text.Json;
using CrmGuys.Dataverse.Core;
using Microsoft.Extensions.DependencyInjection;

namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>Runs dv in-process against a temporary home and working directory.</summary>
public sealed class DvHarness : IDisposable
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

    public Action<IServiceCollection>? ConfigureServices { get; set; }

    public async Task<DvResult> RunAsync(params string[] args)
    {
        var settings = new CliSettings(Home, WorkingDirectory, name => EnvironmentVariables.GetValueOrDefault(name));
        await using var services = CliServices.Build(settings, ConfigureServices);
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

public sealed record DvResult(int ExitCode, string Output, string Error)
{
    /// <summary>Parses standard output as exactly one JSON document.</summary>
    public JsonElement Json()
    {
        using var document = JsonDocument.Parse(Output);
        return document.RootElement.Clone();
    }
}
