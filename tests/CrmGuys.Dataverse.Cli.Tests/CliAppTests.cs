using System.CommandLine;

namespace CrmGuys.Dataverse.Cli.Tests;

public class CliAppTests
{
    [Theory]
    [InlineData("--version")]
    [InlineData("--help")]
    public void Built_in_options_succeed(string option)
    {
        var (exitCode, output, _) = Run(option);

        Assert.Equal(0, exitCode);
        Assert.NotEmpty(output);
    }

    [Fact]
    public void Unknown_command_fails_and_reports_it()
    {
        var (exitCode, _, error) = Run("no-such-command");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("no-such-command", error, StringComparison.Ordinal);
    }

    private static (int ExitCode, string Output, string Error) Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = CliApp.CreateRootCommand()
            .Parse(args)
            .Invoke(new InvocationConfiguration { Output = output, Error = error });
        return (exitCode, output.ToString(), error.ToString());
    }
}
