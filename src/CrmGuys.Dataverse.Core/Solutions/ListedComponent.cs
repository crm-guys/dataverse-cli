using System.Text.Json.Serialization;

namespace CrmGuys.Dataverse.Core.Solutions;

/// <summary>What a table brings along in a solution, from <c>rootcomponentbehavior</c>.</summary>
public enum TableBehavior
{
    /// <summary>The table with its properties and all its subcomponents.</summary>
    All,

    /// <summary>The table's properties, and of its subcomponents only those the solution lists.</summary>
    WithoutSubcomponents,

    /// <summary>The table without its properties, and of its subcomponents only those the solution lists.</summary>
    Shell,
}

/// <summary>The components of a solution.</summary>
/// <param name="Solution">The unique name of the solution.</param>
/// <param name="Components">
/// The components, each with the components that belong to it nested below; a flat list when
/// filtered by type.
/// </param>
public sealed record ComponentListing(string Solution, IReadOnlyList<ListedComponent> Components);

/// <summary>A component of a solution.</summary>
/// <param name="Type">
/// The name of the component type, such as <c>table</c>, <c>form</c> or <c>appsetting</c>, or
/// <see langword="null"/> for a type dv does not know.
/// </param>
/// <param name="ComponentType">The component type number.</param>
/// <param name="Id">The metadata ID of a table, column, choice, relationship or key; the record ID of anything else.</param>
/// <param name="Name">The name, or <see langword="null"/> when dv cannot read it.</param>
/// <param name="DisplayName">The display name in the user's language, for tables, columns, choices and keys.</param>
/// <param name="Behavior">What a table brings along; <see langword="null"/> for anything else.</param>
/// <param name="Parent">The component it belongs to, in a list filtered by type; otherwise <see langword="null"/>.</param>
/// <param name="Components">The components that belong to it, or <see langword="null"/> when there are none.</param>
public sealed record ListedComponent(
    string? Type,
    int ComponentType,
    Guid Id,
    string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DisplayName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TableBehavior? Behavior = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ComponentParent? Parent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ListedComponent>? Components = null);

/// <summary>The component another component belongs to, such as the table of a form.</summary>
/// <param name="Type">The name of the component type, or <see langword="null"/> for a type dv does not know.</param>
/// <param name="ComponentType">The component type number.</param>
/// <param name="Id">The metadata or record ID.</param>
/// <param name="Name">The name, or <see langword="null"/> when dv cannot read it.</param>
public sealed record ComponentParent(string? Type, int ComponentType, Guid Id, string? Name);
