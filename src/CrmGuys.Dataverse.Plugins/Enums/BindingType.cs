namespace CrmGuys.Dataverse.Plugins;

/// <summary>What a custom API is bound to.</summary>
public enum BindingType
{
    /// <summary>Nothing.</summary>
    Global = 0,

    /// <summary>A record of a table.</summary>
    Entity = 1,

    /// <summary>A collection of records of a table.</summary>
    EntityCollection = 2,
}
