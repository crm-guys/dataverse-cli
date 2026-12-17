using System.Diagnostics;
using System.Text;

namespace CrmGuys.Dataverse.Cli.Tests;

/// <summary>
/// Runs the built dv.exe in a hidden console of its own with code page 850, because the code page
/// belongs to a real console and the in-process harness writes to strings.
/// </summary>
public sealed class ConsoleEncodingTests
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [Fact]
    public async Task Redirected_output_is_utf8_in_a_console_with_another_code_page()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows consoles have code pages.");

        var (output, error) = await RunInConsoleAsync("\"{dv}\" Französisch-€ --json");

        Assert.Contains("'Französisch-€'", StrictUtf8.GetString(output), StringComparison.Ordinal);
        Assert.Contains("'Französisch-€'", StrictUtf8.GetString(error), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_console_keeps_its_code_page_after_the_run()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows consoles have code pages.");

        // chcp shows the input code page, so Windows PowerShell reads the output code page
        var (output, _) = await RunInConsoleAsync(
            "\"{dv}\" --version >nul & powershell -NoProfile -NonInteractive -Command [Console]::OutputEncoding.CodePage");

        Assert.Equal("850", Encoding.ASCII.GetString(output).Trim());
    }

    private static async Task<(byte[] Output, byte[] Error)> RunInConsoleAsync(string command)
    {
        var dv = Path.Combine(AppContext.BaseDirectory, "dv.exe");
        var startInfo = new ProcessStartInfo("cmd.exe", $"/d /s /c \"chcp 850 >nul & {command.Replace("{dv}", dv, StringComparison.Ordinal)}\"")
        {
            // a console of its own, so changing its code page cannot affect the test run
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(startInfo)!;
        var cancellationToken = TestContext.Current.CancellationToken;
        var output = ReadAllAsync(process.StandardOutput.BaseStream, cancellationToken);
        var error = ReadAllAsync(process.StandardError.BaseStream, cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (await output, await error);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}
