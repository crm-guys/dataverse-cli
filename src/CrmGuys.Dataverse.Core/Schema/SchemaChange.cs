namespace CrmGuys.Dataverse.Core.Schema;

/// <summary>The result of creating a table, column or choice.</summary>
/// <typeparam name="T">The kind of component.</typeparam>
/// <param name="Component">The component, as it exists now.</param>
/// <param name="Created">Whether it was created; <see langword="false"/> when it existed already and was left unchanged.</param>
/// <param name="AddedToSolution">Whether an existing component was added to the solution; always <see langword="false"/> when <paramref name="Created"/> is <see langword="true"/>, because creating adds it.</param>
/// <param name="Solution">The unique name of the solution the component is in.</param>
public sealed record SchemaChange<T>(T Component, bool Created, bool AddedToSolution, string Solution)
{
    /// <summary>
    /// Gets the logical names of the tables added to the solution as a shell, without their columns,
    /// forms, views or properties, before a column was created: its table and the tables a lookup
    /// refers to, unless the solution held them already. Empty for tables and choices.
    /// </summary>
    public IReadOnlyList<string> TablesAddedToSolution { get; init; } = [];
}
