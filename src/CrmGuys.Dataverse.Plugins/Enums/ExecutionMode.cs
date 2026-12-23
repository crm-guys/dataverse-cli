namespace CrmGuys.Dataverse.Plugins;

/// <summary>Whether a step runs within the operation or as a system job.</summary>
public enum ExecutionMode
{
    /// <summary>Runs within the operation.</summary>
    Synchronous = 0,

    /// <summary>Runs later as a system job.</summary>
    Asynchronous = 1,
}
