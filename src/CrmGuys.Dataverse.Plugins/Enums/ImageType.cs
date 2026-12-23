namespace CrmGuys.Dataverse.Plugins;

/// <summary>When a snapshot of the record is taken.</summary>
public enum ImageType
{
    /// <summary>Before the main operation.</summary>
    PreImage = 0,

    /// <summary>After the main operation.</summary>
    PostImage = 1,

    /// <summary>Before and after the main operation.</summary>
    Both = 2,
}
