namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>Whether a column must have a value.</summary>
public enum RequiredLevel
{
    /// <summary>The column is optional.</summary>
    None,

    /// <summary>Forms recommend a value.</summary>
    Recommended,

    /// <summary>Forms and the API require a value (business required).</summary>
    Required,
}

/// <summary>Writes required levels in the shape of the Web API.</summary>
internal static class RequiredLevels
{
    /// <summary>Gets a required level as the Web API's <c>AttributeRequiredLevelManagedProperty</c>.</summary>
    /// <param name="level">The level.</param>
    /// <returns>The managed property.</returns>
    internal static Dictionary<string, object?> ToMetadata(RequiredLevel level) => new()
    {
        ["Value"] = level switch
        {
            RequiredLevel.None => "None",
            RequiredLevel.Recommended => "Recommended",
            RequiredLevel.Required => "ApplicationRequired",
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
        },
        ["CanBeChanged"] = true,
        ["ManagedPropertyLogicalName"] = "canmodifyrequirementlevelsettings",
    };
}
