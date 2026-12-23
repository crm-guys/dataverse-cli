namespace CrmGuys.Dataverse.Plugins;

/// <summary>Where a step runs.</summary>
public enum Deployment
{
    /// <summary>On the server.</summary>
    ServerOnly = 0,

    /// <summary>In the Outlook client while it is offline.</summary>
    MicrosoftDynamicsCRMClientforOutlookOnly = 1,

    /// <summary>On the server and in the offline Outlook client.</summary>
    Both = 2,
}
