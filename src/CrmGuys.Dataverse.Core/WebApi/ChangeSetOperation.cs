namespace CrmGuys.Dataverse.Core.WebApi;

/// <summary>One write of a change set, which Dataverse applies completely or not at all.</summary>
/// <param name="Method">POST, PATCH or DELETE.</param>
/// <param name="Path">The path relative to the Web API.</param>
/// <param name="Body">The values, serialized as JSON, or <see langword="null"/> for none.</param>
/// <param name="Description">What the operation does, such as <c>create step 'x'</c>; put in front of the error message when it fails.</param>
internal sealed record ChangeSetOperation(HttpMethod Method, string Path, object? Body, string Description)
{
    /// <summary>Gets the unique name of the solution the written record is added to, or <see langword="null"/> for none.</summary>
    internal string? Solution { get; init; }
}
