namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>The kinds of components that can be added to a solution.</summary>
public enum ComponentKind
{
    /// <summary>A table.</summary>
    Table,

    /// <summary>A form, including dashboards.</summary>
    Form,

    /// <summary>A system view.</summary>
    View,

    /// <summary>A web resource.</summary>
    WebResource,

    /// <summary>A column of a table.</summary>
    Column,
}

/// <summary>A component of a solution.</summary>
/// <param name="Kind">The kind of component.</param>
/// <param name="Id">The ID: the metadata ID of a table or column, the record ID of anything else.</param>
/// <param name="Name">The logical name of a table or column, the name of anything else.</param>
/// <param name="Table">The logical name of the table a form, view or column belongs to, or <see langword="null"/>.</param>
public sealed record SolutionComponent(ComponentKind Kind, Guid Id, string Name, string? Table);

/// <summary>The result of adding an existing component to a solution.</summary>
/// <param name="Component">The component.</param>
/// <param name="AddedToSolution">Whether it was added; <see langword="false"/> when the solution held it already.</param>
/// <param name="TableAddedToSolution">Whether the table of a form, view or column was added as a shell along with it.</param>
/// <param name="Solution">The unique name of the solution.</param>
public sealed record ComponentAddition(SolutionComponent Component, bool AddedToSolution, bool TableAddedToSolution, string Solution);
