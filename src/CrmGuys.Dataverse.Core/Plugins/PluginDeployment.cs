namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>What a deployment does with registrations.</summary>
public enum PluginDeployMode
{
    /// <summary>Creates, changes and deletes, so that the environment matches the assembly.</summary>
    Sync,

    /// <summary>Creates and changes, and keeps what the assembly no longer declares.</summary>
    Add,

    /// <summary>Only deletes what the assembly no longer declares; does not upload the assembly.</summary>
    Delete,
}

/// <summary>The kind of a plugin registration.</summary>
public enum PluginPart
{
    /// <summary>The assembly.</summary>
    Assembly,

    /// <summary>A plugin class.</summary>
    Type,

    /// <summary>A step.</summary>
    Step,

    /// <summary>An image of a step.</summary>
    Image,

    /// <summary>A custom API.</summary>
    CustomApi,

    /// <summary>A request parameter of a custom API.</summary>
    RequestParameter,

    /// <summary>A response property of a custom API.</summary>
    ResponseProperty,
}

/// <summary>What happens to a registration.</summary>
public enum PluginAction
{
    /// <summary>It is created.</summary>
    Create,

    /// <summary>It is changed.</summary>
    Update,

    /// <summary>It is deleted and created again, because Dataverse does not allow the change.</summary>
    Recreate,

    /// <summary>It is deleted.</summary>
    Delete,

    /// <summary>It exists and is added to the solution.</summary>
    AddToSolution,
}

/// <summary>Why a registration that the assembly does not declare stays.</summary>
public enum KeptReason
{
    /// <summary><see cref="PluginDeployMode.Add"/> deletes nothing.</summary>
    AddMode,

    /// <summary>It belongs to a managed solution.</summary>
    Managed,

    /// <summary>It is not in the solution of the deployment.</summary>
    OutsideSolution,

    /// <summary>Its class is in the assembly but declares no registrations in a format dv reads.</summary>
    NoDeclarations,
}

/// <summary>A change of a deployment.</summary>
/// <param name="Action">What happens.</param>
/// <param name="Kind">The kind of registration.</param>
/// <param name="Name">The name; images and parameters start with the name of their step or custom API.</param>
/// <param name="Id">The ID after the change, or before it for a deleted registration.</param>
/// <param name="Changed">The changed properties; empty unless something is updated or recreated.</param>
public sealed record PluginChange(PluginAction Action, PluginPart Kind, string Name, Guid Id, IReadOnlyList<string> Changed);

/// <summary>A registration that differs from the assembly and stays as it is.</summary>
/// <param name="Kind">The kind of registration.</param>
/// <param name="Name">The name.</param>
/// <param name="Id">The ID.</param>
/// <param name="Reason">Why it stays.</param>
public sealed record KeptRegistration(PluginPart Kind, string Name, Guid Id, KeptReason Reason);

/// <summary>The result of a deployment, or of its preview.</summary>
/// <param name="Assembly">The assembly name.</param>
/// <param name="Version">The version of the local assembly.</param>
/// <param name="Solution">The unique name of the solution.</param>
/// <param name="Mode">The mode.</param>
/// <param name="Changes">The changes, in the order they are made; empty when everything matches.</param>
/// <param name="Kept">What stays although the assembly does not declare it.</param>
public sealed record PluginDeployment(
    string Assembly,
    string Version,
    string Solution,
    PluginDeployMode Mode,
    IReadOnlyList<PluginChange> Changes,
    IReadOnlyList<KeptRegistration> Kept);
