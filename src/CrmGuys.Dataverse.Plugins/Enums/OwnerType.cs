namespace CrmGuys.Dataverse.Plugins;

/// <summary>What kind of record owns a custom API.</summary>
public enum OwnerType
{
    /// <summary>A user.</summary>
    SystemUser = 0,

    /// <summary>A team.</summary>
    Team = 1,
}
