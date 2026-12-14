namespace CrmGuys.Dataverse.Cli.Tests;

public sealed class CliAppTests : IDisposable
{
    private readonly DvHarness _dv = new();

    public void Dispose() => _dv.Dispose();

    [Theory]
    [InlineData("--version")]
    [InlineData("--help")]
    public async Task Built_in_options_succeed(string option)
    {
        var result = await _dv.RunAsync(option);

        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.Output);
    }

    [Theory]
    [InlineData("no-such-command")]
    [InlineData("profile", "create", "dev")]
    [InlineData("profile", "create", "dev", "--environment", "http://insecure.example.com")]
    [InlineData("profile", "list", "--no-such-option")]
    public async Task An_invalid_command_line_is_a_usage_error(params string[] args)
    {
        var result = await _dv.RunAsync(args);

        Assert.Equal(2, result.ExitCode);
        Assert.NotEmpty(result.Error);
    }

    [Fact]
    public async Task A_command_group_without_a_subcommand_is_a_usage_error()
    {
        var result = await _dv.RunAsync("profile");

        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public async Task With_json_an_invalid_command_line_writes_one_error_document_to_stdout()
    {
        var result = await _dv.RunAsync("profile", "create", "dev", "--json");

        Assert.Equal(2, result.ExitCode);
        var error = result.Json().GetProperty("error");
        Assert.Equal("usage", error.GetProperty("kind").GetString());
        Assert.Contains("--environment", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("--environment", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Global_options_are_accepted_before_the_command()
    {
        var result = await _dv.RunAsync("--json", "profile", "list");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(0, result.Json().GetProperty("profiles").GetArrayLength());
    }
}
