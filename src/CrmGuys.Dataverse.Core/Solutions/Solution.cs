using CrmGuys.Dataverse.Core.Publishers;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>A solution in a Dataverse environment.</summary>
/// <param name="Id">The solution ID.</param>
/// <param name="UniqueName">The unique name.</param>
/// <param name="DisplayName">The display name (Dataverse calls it friendly name).</param>
/// <param name="Version">The version as Dataverse reports it.</param>
/// <param name="IsManaged">Whether the solution is managed.</param>
/// <param name="Description">The description, if any.</param>
/// <param name="Publisher">The publisher of the solution.</param>
public sealed record Solution(
    Guid Id,
    string UniqueName,
    string DisplayName,
    string Version,
    bool IsManaged,
    string? Description,
    Publisher Publisher);

/// <summary>Which visible solutions <see cref="SolutionService.ListAsync"/> returns. Set conditions combine with AND.</summary>
public sealed record SolutionFilter
{
    /// <summary>Gets whether managed solutions are listed too; by default only unmanaged ones are.</summary>
    public bool IncludeManaged { get; init; }

    /// <summary>
    /// Gets text that the unique name or the display name must contain, case-insensitive, if any.
    /// It is matched as written: <c>_</c>, <c>%</c> and <c>[</c> are no wildcards.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>Gets the unique name of the publisher whose solutions are listed, if any.</summary>
    public string? Publisher { get; init; }
}

/// <summary>The values of a solution to create.</summary>
/// <param name="UniqueName">The unique name; see <see cref="SolutionService.CreateAsync"/> for the rules.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Publisher">The publisher of the solution.</param>
/// <param name="Version">The initial version; 1.0.0.0 when <see langword="null"/>.</param>
/// <param name="Description">The description, if any.</param>
public sealed record NewSolution(
    string UniqueName,
    string DisplayName,
    Publisher Publisher,
    SolutionVersion? Version = null,
    string? Description = null);

/// <summary>The result of changing a solution's version.</summary>
/// <param name="UniqueName">The unique name of the solution.</param>
/// <param name="PreviousVersion">The version before the change, as Dataverse reported it.</param>
/// <param name="Version">The version after the change.</param>
public sealed record SolutionVersionChange(string UniqueName, string PreviousVersion, SolutionVersion Version);
