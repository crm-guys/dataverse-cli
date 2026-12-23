namespace CrmGuys.Dataverse.Plugins;

/// <summary>Which steps other plugins can register on a custom API.</summary>
public enum AllowedCustomProcessingStepType
{
    /// <summary>No steps.</summary>
    None = 0,

    /// <summary>Asynchronous steps only.</summary>
    AsyncOnly = 1,

    /// <summary>Synchronous and asynchronous steps.</summary>
    SyncAndAsync = 2,
}
