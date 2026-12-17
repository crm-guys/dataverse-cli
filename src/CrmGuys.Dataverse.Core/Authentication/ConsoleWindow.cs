using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CrmGuys.Dataverse.Core.Authentication;

/// <summary>The window that the dialog of the Windows sign-in broker belongs to.</summary>
internal static class ConsoleWindow
{
    // GA_ROOTOWNER: Windows Terminal hosts the console in a hidden window; its root owner is the
    // terminal window people see.
    private const uint RootOwner = 3;

    /// <summary>Gets the console or terminal window that runs dv.</summary>
    /// <returns>The window handle, or zero outside Windows or without a console.</returns>
    internal static IntPtr Handle() =>
        OperatingSystem.IsWindows() ? GetAncestor(GetConsoleWindow(), RootOwner) : IntPtr.Zero;

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetConsoleWindow();

    [SupportedOSPlatform("windows")]
    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);
}
