namespace CrmGuys.Dataverse.Core.WebResources;

/// <summary>What a deployment of web resources does besides creating and changing them.</summary>
/// <param name="Prune">Whether web resources of the solution that are not among the files are deleted.</param>
/// <param name="OverwriteDraft">Whether unpublished changes in the environment are replaced.</param>
public readonly record struct WebResourceDeployOptions(bool Prune, bool OverwriteDraft);

/// <summary>What happens to a web resource.</summary>
public enum WebResourceAction
{
    /// <summary>It is created.</summary>
    Create,

    /// <summary>It is changed.</summary>
    Update,

    /// <summary>It exists and is added to the solution.</summary>
    AddToSolution,

    /// <summary>Its unpublished version matches the file already and is published.</summary>
    Publish,

    /// <summary>It is deleted.</summary>
    Delete,
}

/// <summary>Why a web resource of the solution that is not among the files stays.</summary>
public enum KeptWebResourceReason
{
    /// <summary>Only <see cref="WebResourceDeployOptions.Prune"/> deletes web resources.</summary>
    NotPruned,

    /// <summary>It belongs to a managed solution.</summary>
    Managed,
}

/// <summary>A change of a deployment.</summary>
/// <param name="Action">What happens.</param>
/// <param name="Name">The unique name of the web resource.</param>
/// <param name="Id">The ID of the web resource.</param>
/// <param name="Changed">The changed columns, such as <c>content</c>; empty unless it is updated.</param>
public sealed record WebResourceChange(WebResourceAction Action, string Name, Guid Id, IReadOnlyList<string> Changed);

/// <summary>A web resource of the solution that is not among the files and stays.</summary>
/// <param name="Name">The unique name.</param>
/// <param name="Id">The ID.</param>
/// <param name="Reason">Why it stays.</param>
public sealed record KeptWebResource(string Name, Guid Id, KeptWebResourceReason Reason);

/// <summary>The result of a deployment, or of its preview.</summary>
/// <param name="Solution">The unique name of the solution.</param>
/// <param name="Changes">The changes, in the order they are made; empty when everything matches.</param>
/// <param name="Kept">The web resources of the solution that are not among the files and stay.</param>
/// <param name="Unchanged">How many files match their web resource already.</param>
public sealed record WebResourceDeployment(
    string Solution,
    IReadOnlyList<WebResourceChange> Changes,
    IReadOnlyList<KeptWebResource> Kept,
    int Unchanged);
