namespace CrmGuys.Dataverse.Cli;

/// <summary>The process exit codes of <c>dv</c>.</summary>
internal static class ExitCodes
{
    /// <summary>The command succeeded.</summary>
    internal const int Success = 0;

    /// <summary>The command failed.</summary>
    internal const int Failure = 1;

    /// <summary>The command line or an input value is invalid; nothing was done.</summary>
    internal const int Usage = 2;
}
