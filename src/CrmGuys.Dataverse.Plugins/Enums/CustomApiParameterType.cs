namespace CrmGuys.Dataverse.Plugins;

/// <summary>The type of a request parameter or response property.</summary>
public enum CustomApiParameterType
{
    /// <summary><see cref="bool"/>.</summary>
    Boolean = 0,

    /// <summary><see cref="System.DateTime"/>.</summary>
    DateTime = 1,

    /// <summary><see cref="decimal"/>.</summary>
    Decimal = 2,

    /// <summary><see cref="Microsoft.Xrm.Sdk.Entity"/>.</summary>
    Entity = 3,

    /// <summary><see cref="Microsoft.Xrm.Sdk.EntityCollection"/>.</summary>
    EntityCollection = 4,

    /// <summary><see cref="Microsoft.Xrm.Sdk.EntityReference"/>.</summary>
    EntityReference = 5,

    /// <summary><see cref="double"/>.</summary>
    Float = 6,

    /// <summary><see cref="int"/>.</summary>
    Integer = 7,

    /// <summary><see cref="Microsoft.Xrm.Sdk.Money"/>.</summary>
    Money = 8,

    /// <summary><see cref="Microsoft.Xrm.Sdk.OptionSetValue"/>.</summary>
    Picklist = 9,

    /// <summary><see cref="string"/>.</summary>
    String = 10,

    /// <summary>An array of <see cref="string"/>.</summary>
    StringArray = 11,

    /// <summary><see cref="System.Guid"/>.</summary>
    Guid = 12,
}
