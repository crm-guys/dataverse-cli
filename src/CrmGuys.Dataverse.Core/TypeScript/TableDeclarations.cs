using static CrmGuys.Dataverse.Core.TypeScript.TypeScriptText;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Writes what XrmQuery needs to know about tables, in the format of XrmDefinitelyTyped.</summary>
/// <param name="ns">The namespace of the interfaces, or an empty string for none.</param>
/// <param name="tables">All tables that are generated.</param>
internal sealed class TableDeclarations(string ns, IReadOnlyList<TableModel> tables)
{
    private readonly HashSet<string> _schemaNames = [.. tables.Select(t => t.SchemaName)];

    /// <summary>Writes the empty interfaces of all tables, which the files of the tables extend.</summary>
    /// <returns>The lines.</returns>
    internal IEnumerable<string> Shared() =>
    [
        .. Interface("WebMappingRetrieve<ISelect, IExpand, IFilter, IFixed, Result, FormattedResult>", null, []),
        .. Interface("WebMappingCUDA<ICreate, IUpdate, ISelect>", null, []),
        .. Interface("WebMappingRelated<ISingle, IMultiple>", null, []),
        .. InNamespace(
        [
            .. Interface("WebEntity", null, []),
            .. Interface("WebEntity_Fixed", null, ["\"@odata.etag\": string"]),
            .. tables.SelectMany(Empty),
        ]),
    ];

    /// <summary>Writes the interfaces of a table.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The lines.</returns>
    internal IEnumerable<string> Table(TableModel table)
    {
        var name = table.SchemaName;
        var columns = table.Columns.ToDictionary(c => c.Name);
        var related = table.Relationships.Where(r => _schemaNames.Contains(r.RelatedSchemaName)).ToList();

        return
        [
            .. InNamespace(
            [
                .. Interface($"{name}_Base", "WebEntity", Distinct(table.Columns.Where(c => c.Kind != ColumnKind.Lookup).SelectMany(BaseMembers))),
                .. Interface($"{name}_Relationships", null, Numbered(related.Where(r => !columns.ContainsKey(r.NavigationProperty)).Select(r =>
                    new Member($"{r.NavigationProperty}", $"?: {OrNull(ResultType(r))}")))),
                .. Interface(name, $"{name}_Base, {name}_Relationships", Bindings(create: true, update: true)),
                .. Interface($"{name}_Create", name, Bindings(create: true, update: false)),
                .. Interface($"{name}_Update", name, Bindings(create: false, update: true)),
                .. Interface($"{name}_Select", null, Numbered(table.Columns.Select(c => Select(name, c)))),
                .. Interface($"{name}_Filter", null, Numbered(table.Columns.Select(Filter))),
                .. Interface($"{name}_Expand", null, Numbered(Expand(name, related))),
                .. Interface($"{name}_FormattedResult", null, Distinct(table.Columns.Where(HasFormattedValue).SelectMany(FormattedMembers))),
                .. Interface($"{name}_Result", $"{name}_Base, {name}_Relationships", ["\"@odata.etag\": string", .. Distinct(table.Columns
                    .Where(c => c.Kind == ColumnKind.Lookup)
                    .Select(c => new Member($"{c.Name}_guid", $": {OrNull(c.Type)}")))]),
                .. Interface($"{name}_RelatedOne", null, Numbered(RelatedOne(related))),
                .. Interface($"{name}_RelatedMany", null, Numbered(related.Where(r => !r.IsLookup).Select(r => new Member(r.NavigationProperty, $": {Retrieve(r.RelatedSchemaName)}")))),
            ]),
            .. table.EntitySetName is { } set
                ? new[]
                {
                    Interface("WebEntitiesRetrieve", null, [$"{set}: {Retrieve(name)}"]),
                    Interface("WebEntitiesRelated", null, [$"{set}: WebMappingRelated<{Qualified(name, "RelatedOne", "RelatedMany")}>"]),
                    Interface("WebEntitiesCUDA", null, [$"{set}: WebMappingCUDA<{Qualified(name, "Create", "Update", "Select")}>"]),
                }.SelectMany(lines => lines)
                : [],
        ];

        IEnumerable<string> Bindings(bool create, bool update) => Numbered(table.Relationships
            .Where(r => r.IsLookup && columns.TryGetValue(r.ColumnName, out var column) && column.CanCreate == create && column.CanUpdate == update)
            .Select(r => new Member($"{r.NavigationProperty}_bind${r.RelatedSetName}", "?: string | null")));
    }

    private static IEnumerable<string> Empty(TableModel table)
    {
        var name = table.SchemaName;
        return
        [
            .. Interface($"{name}_Base", "WebEntity", []),
            .. Interface($"{name}_Fixed", "WebEntity_Fixed", [$"{table.IdColumn}: string"]),
            .. Interface(name, $"{name}_Base, {name}_Relationships", []),
            .. Interface($"{name}_Relationships", null, []),
            .. Interface($"{name}_Result", $"{name}_Base, {name}_Relationships", []),
            .. Interface($"{name}_FormattedResult", null, []),
            .. Interface($"{name}_Select", null, []),
            .. Interface($"{name}_Expand", null, []),
            .. Interface($"{name}_Filter", null, []),
            .. Interface($"{name}_Create", name, []),
            .. Interface($"{name}_Update", name, []),
        ];
    }

    private static string ResultType(RelationshipModel relationship) => $"{relationship.RelatedSchemaName}_Result{(relationship.IsLookup ? string.Empty : "[]")}";

    // the values that come with a column: money brings its currency along
    private static IEnumerable<(string Name, string FormattedName, string Type)> Values(ColumnModel column) => column.Kind switch
    {
        ColumnKind.Lookup => [($"{column.Name}_guid", $"{column.Name}_formatted", column.Type)],
        ColumnKind.Money =>
        [
            (column.Name, $"{column.Name}_formatted", column.Type),
            ("transactioncurrencyid_guid", "transactioncurrencyid_formatted", "string"),
        ],
        ColumnKind.Decimal => [(column.Name, $"{column.Name}_formatted", "number")],
        _ => [(column.Name, $"{column.Name}_formatted", column.Type)],
    };

    private static bool HasFormattedValue(ColumnModel column) =>
        column.Kind is ColumnKind.Lookup or ColumnKind.Money or ColumnKind.Choice or ColumnKind.MultiChoice || column.Type == "Date";

    private static IEnumerable<Member> BaseMembers(ColumnModel column) => Values(column).Select(v => new Member(v.Name, $"?: {OrNull(v.Type)}"));

    private static IEnumerable<Member> FormattedMembers(ColumnModel column) => Values(column).Select(v => new Member(v.FormattedName, "?: string"));

    private static Member Select(string table, ColumnModel column)
    {
        var values = Values(column).ToList();
        var result = string.Join("; ", values.Select(v => $"{v.Name}: {OrNull(v.Type)}"));
        var formatted = HasFormattedValue(column) ? string.Join("; ", values.Select(v => $"{v.FormattedName}?: string")) : string.Empty;
        return new Member(values[0].Name, $": WebAttribute<{table}_Select, {{ {result} }}, {{ {formatted} }}>");
    }

    private static Member Filter(ColumnModel column) => new(
        column.Kind == ColumnKind.Lookup ? $"{column.Name}_guid" : column.Name,
        $": {(column.Kind is ColumnKind.Lookup or ColumnKind.Id ? "XQW.Guid" : column.Type)}");

    private static IEnumerable<Member> Expand(string table, List<RelationshipModel> related)
    {
        // an owner is a user or a team; XrmQuery gets one entry that fits both
        var owners = related.Where(r => r.ColumnName == "ownerid").Reverse().ToList();
        if (owners.Count > 0)
        {
            yield return new Member(
                owners[0].NavigationProperty,
                $": WebExpand<{table}_Expand, {Join(r => $"{r.RelatedSchemaName}_Select")}, {Join(r => $"{r.RelatedSchemaName}_Filter")}, {Join(Result)}>");
        }

        foreach (var r in related.Where(r => r.ColumnName != "ownerid"))
        {
            yield return new Member(r.NavigationProperty, $": WebExpand<{table}_Expand, {r.RelatedSchemaName}_Select, {r.RelatedSchemaName}_Filter, {Result(r)}>");
        }

        string Join(Func<RelationshipModel, string> part) => string.Join(" & ", owners.Select(part));

        static string Result(RelationshipModel r) => $"{{ {r.NavigationProperty}: {ResultType(r)} }}";
    }

    private static IEnumerable<string> Numbered(IEnumerable<Member> members) => members
        .GroupBy(m => m.Name)
        .SelectMany(group => group.Select((m, i) => i == 0 ? m : m with { Name = $"{m.Name}{i}" }))
        .OrderBy(m => m.Name, StringComparer.Ordinal)
        .Select(m => m.ToString());

    private static IEnumerable<string> Distinct(IEnumerable<Member> members) =>
        members.DistinctBy(m => m.Name).OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => m.ToString());

    private IEnumerable<Member> RelatedOne(List<RelationshipModel> related)
    {
        var owners = related.Where(r => r.IsLookup && r.NavigationProperty == "ownerid").Reverse().ToList();
        if (owners.Count > 0)
        {
            yield return new Member("ownerid", $": {string.Join(" & ", owners.Select(r => Retrieve(r.RelatedSchemaName)))}");
        }

        foreach (var r in related.Where(r => r.IsLookup && r.NavigationProperty != "ownerid"))
        {
            yield return new Member(r.NavigationProperty, $": {Retrieve(r.RelatedSchemaName)}");
        }
    }

    private string Retrieve(string schemaName) =>
        $"WebMappingRetrieve<{Qualified(schemaName, "Select", "Expand", "Filter", "Fixed", "Result", "FormattedResult")}>";

    private string Qualified(string schemaName, params string[] parts) =>
        string.Join(",", parts.Select(part => $"{(ns.Length == 0 ? string.Empty : $"{ns}.")}{schemaName}_{part}"));

    private IEnumerable<string> InNamespace(IEnumerable<string> lines) => ns.Length == 0 ? lines : Block($"declare namespace {ns}", lines);

    // the type starts with ':' or '?:'
    private sealed record Member(string Name, string Type)
    {
        public override string ToString() => Name + Type;
    }
}
