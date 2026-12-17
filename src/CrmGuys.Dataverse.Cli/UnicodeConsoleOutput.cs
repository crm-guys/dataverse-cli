using System.Text;

namespace CrmGuys.Dataverse.Cli;

/// <summary>
/// Makes output keep every character on Windows, whatever code page the console has: the console
/// receives Unicode directly, and files and pipes receive UTF-8. The console's code page stays as it is.
/// </summary>
internal static class UnicodeConsoleOutput
{
    /// <summary>
    /// Sets up standard output and standard error. Call it before anything writes to the console.
    /// </summary>
    internal static void Enable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // with UTF-16, .NET writes to a console as text and leaves its code page alone, but would
        // also write UTF-16 to files and pipes
        Console.OutputEncoding = Encoding.Unicode;
        if (Console.IsOutputRedirected)
        {
            Console.SetOut(Utf8Writer(Console.OpenStandardOutput()));
        }

        if (Console.IsErrorRedirected)
        {
            Console.SetError(Utf8Writer(Console.OpenStandardError()));
        }
    }

    private static StreamWriter Utf8Writer(Stream stream) =>
        new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
}
