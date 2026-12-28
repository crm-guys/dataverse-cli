using System.Text.Json;
using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.TypeScript;

/// <summary>Reads the tables, forms and choices that declarations are generated for.</summary>
/// <param name="client">The client of the environment.</param>
internal sealed class EnvironmentReader(DataverseClient client)
{
    private const string OneToMany =
        "SchemaName,ReferencedEntity,ReferencingEntity,ReferencedAttribute,ReferencingAttribute,ReferencedEntityNavigationPropertyName,ReferencingEntityNavigationPropertyName";

    private const string ManyToMany =
        "SchemaName,Entity1LogicalName,Entity2LogicalName,IntersectEntityName,Entity1NavigationPropertyName,Entity2NavigationPropertyName";

    // keeps the URL of a query well below Dataverse's limit
    private const int FilterValues = 25;

    /// <summary>Gets how many requests run at the same time. Dataverse allows a user 52.</summary>
    internal int Parallelism { get; init; } = 8;

    /// <summary>Reads the environment.</summary>
    /// <param name="settings">What to read.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The language that was used, and what was read.</returns>
    /// <exception cref="InputException">A table does not exist, or the language is not provisioned.</exception>
    /// <exception cref="DataverseException">A solution does not exist, or a request failed.</exception>
    internal async Task<(int Language, EnvironmentModel Model)> ReadAsync(TypeScriptSettings settings, CancellationToken cancellationToken)
    {
        var languages = await LabelLanguages.LoadAsync(client, settings.Language, cancellationToken).ConfigureAwait(false);
        var supported = await client.GetAsync<LocaleIdsRecord>("RetrieveAvailableLanguages()", cancellationToken).ConfigureAwait(false);
        var all = await client.GetCollectionAsync<TableRecord>("EntityDefinitions?$select=MetadataId,LogicalName,SchemaName,EntitySetName", cancellationToken)
            .ConfigureAwait(false);
        var byName = all.ToDictionary(t => t.LogicalName);
        var solutions = new List<Solution>();
        foreach (var name in settings.Solutions)
        {
            solutions.Add(await new SolutionService(client).GetAsync(name, cancellationToken).ConfigureAwait(false));
        }

        var names = await TableNamesAsync(settings, solutions, all, cancellationToken).ConfigureAwait(false);
        var tables = await ReadTablesAsync(names, cancellationToken).ConfigureAwait(false);

        // XrmQuery reaches many-to-many relationships and the parties of an activity through tables of their own
        var linked = tables
            .SelectMany(t => t.ManyToMany.Where(r => r.Entity1 == t.LogicalName && names.Contains(r.Entity2)).Select(r => r.Intersect))
            .Concat(tables.Any(t => t.Columns.Any(c => c.Type == "PartyList")) ? ["activityparty"] : [])
            .Where(name => byName.ContainsKey(name) && !names.Contains(name))
            .ToHashSet();
        tables = [.. tables.Concat(await ReadTablesAsync(linked, cancellationToken).ConfigureAwait(false)).OrderBy(t => t.LogicalName, StringComparer.Ordinal)];

        var schemaNames = tables.Select(t => t.SchemaName).ToHashSet();
        var models = tables.Select(t => Table(t, byName, schemaNames, languages)).ToList();
        return (languages.DefaultLanguage, new EnvironmentModel(
            models,
            await ReadFormsAsync([.. models.Where(t => t.HasForms).Select(t => t.LogicalName)], languages, cancellationToken).ConfigureAwait(false),
            [.. (await client.GetCollectionAsync<ProcessRecord>("workflows?$select=clientdata&$filter=category eq 4 and clientdata ne null", cancellationToken)
                .ConfigureAwait(false)).Select(p => p.ClientData).OfType<string>()],
            await ReadImagesAsync(solutions, cancellationToken).ConfigureAwait(false),
            supported.LocaleIds));
    }

    private static TableModel Table(TableRecord table, Dictionary<string, TableRecord> all, HashSet<string> schemaNames, LabelLanguages languages)
    {
        var choices = new Dictionary<string, ChoiceModel>();
        var columns = new List<ColumnModel>();
        foreach (var column in table.Columns.Where(c => c.AttributeOf is null && !c.LogicalName.StartsWith("yomi", StringComparison.Ordinal)))
        {
            ChoiceModel? choice = null;
            if (column.OptionSet is { } optionSet)
            {
                choice = Choice(optionSet, schemaNames, languages);
                choices.TryAdd(choice.Name, choice);
            }

            if (Column(column, choice?.Name, all) is { } model)
            {
                columns.Add(model);
            }
        }

        return new TableModel(
            table.LogicalName,
            table.SchemaName,
            string.IsNullOrWhiteSpace(table.EntitySetName) ? null : table.EntitySetName,
            table.PrimaryIdAttribute ?? string.Empty,
            table.IsCustomizable?.Value ?? true,
            columns,
            [.. choices.Values],
            [.. Relationships(table, all)]);
    }

    private static ColumnModel? Column(ColumnRecord column, string? choice, Dictionary<string, TableRecord> all)
    {
        (string Type, ColumnKind Kind)? type = column.Type switch
        {
            "Money" => ("number", ColumnKind.Money),
            "Picklist" or "State" or "Status" => (choice ?? "number", ColumnKind.Choice),
            "Virtual" => column.TypeName?.Value == "MultiSelectPicklistType" ? (choice ?? "number", ColumnKind.MultiChoice) : null,
            "Lookup" or "PartyList" or "Customer" or "Owner" => ("string", ColumnKind.Lookup),
            "Uniqueidentifier" => ("string", ColumnKind.Id),
            "Decimal" => ("any", ColumnKind.Decimal),
            "Boolean" => ("boolean", ColumnKind.Plain),
            "DateTime" => ("Date", ColumnKind.Plain),
            "Memo" or "EntityName" or "String" => ("string", ColumnKind.Plain),
            "Integer" or "Double" or "BigInt" => ("number", ColumnKind.Plain),
            _ => ("any", ColumnKind.Plain),
        };
        return type is { } t
            ? new ColumnModel(column.LogicalName, t.Type, t.Kind, column.Targets?.Where(all.ContainsKey).ToList(), column.IsValidForCreate, column.IsValidForUpdate)
            : null;
    }

    private static ChoiceModel Choice(OptionSetRecord optionSet, HashSet<string> schemaNames, LabelLanguages languages)
    {
        var used = new Dictionary<string, int>();
        var options = new List<(string Name, int Value)>();
        foreach (var option in optionSet.Options)
        {
            var name = TypeScriptText.Identifier(Pick(option.Label, languages));
            used[name] = used.GetValueOrDefault(name) + 1;
            options.Add((used[name] == 1 ? name : $"{name}_{used[name]}", option.Value));
        }

        // an enum and the interfaces of a table must not have the same name
        return new ChoiceModel(schemaNames.Contains(optionSet.Name) ? $"{optionSet.Name}_Enum" : optionSet.Name, [.. options.OrderBy(o => o.Value)]);
    }

    private static string? Pick(LabelRecord? label, LabelLanguages languages)
    {
        var texts = LabelRecord.Texts(label);
        return texts.GetValueOrDefault(languages.DefaultLanguage) ?? texts.GetValueOrDefault(languages.BaseLanguage) ?? texts.Values.FirstOrDefault();
    }

    private static IEnumerable<RelationshipModel> Relationships(TableRecord table, Dictionary<string, TableRecord> all)
    {
        foreach (var (relationship, isLookup) in table.OneToMany.Select(r => (r, false)).Concat(table.ManyToOne.Select(r => (r, true))))
        {
            if (!all.TryGetValue(isLookup ? relationship.Referenced : relationship.Referencing, out var other))
            {
                continue;
            }

            var name = relationship.Referenced != relationship.Referencing ? relationship.SchemaName
                : isLookup ? $"Referencing{relationship.SchemaName}" : $"Referenced{relationship.SchemaName}";
            var column = isLookup ? relationship.ReferencingColumn : relationship.ReferencedColumn;
            var property = (isLookup ? relationship.ReferencingProperty : relationship.ReferencedProperty) ?? "navigationPropertyNameNotDefined";
            (string SchemaName, string? SetName)[] targets = other.EntitySetName == "owners"
                ? [("Team", "teams"), ("SystemUser", "systemusers")]
                : [(other.SchemaName, other.EntitySetName)];
            foreach (var target in targets)
            {
                yield return new RelationshipModel(name, column, target.SetName ?? string.Empty, target.SchemaName, property, isLookup);
            }
        }

        foreach (var relationship in table.ManyToMany)
        {
            var isSecond = relationship.Entity2 == table.LogicalName;
            if (all.TryGetValue(isSecond ? relationship.Entity1 : relationship.Entity2, out var other))
            {
                yield return new RelationshipModel(
                    relationship.SchemaName,
                    relationship.SchemaName,
                    other.EntitySetName ?? string.Empty,
                    other.SchemaName,
                    (isSecond ? relationship.Entity1Property : relationship.Entity2Property) ?? "navigationPropertyNameNotDefined",
                    false);
            }
        }
    }

    private async Task<HashSet<string>> TableNamesAsync(
        TypeScriptSettings settings, List<Solution> solutions, IReadOnlyList<TableRecord> all, CancellationToken cancellationToken)
    {
        var names = settings.Tables.Select(t => t.ToLowerInvariant()).ToHashSet();
        var missing = names.Except(all.Select(t => t.LogicalName)).ToList();
        if (missing.Count > 0)
        {
            throw new InputException($"These tables do not exist in {client.Connection.Environment}: {string.Join(", ", missing)}.");
        }

        var byId = all.ToDictionary(t => t.MetadataId, t => t.LogicalName);
        foreach (var solution in solutions)
        {
            names.UnionWith((await ComponentsAsync(solution, SolutionComponents.Entity, cancellationToken).ConfigureAwait(false)).Where(byId.ContainsKey).Select(id => byId[id]));
        }

        return names;
    }

    private async Task<IEnumerable<Guid>> ComponentsAsync(Solution solution, int type, CancellationToken cancellationToken) =>
        (await client.GetCollectionAsync<ComponentRecord>(
            $"solutioncomponents?$select=objectid&$filter=_solutionid_value eq {solution.Id} and componenttype eq {type}", cancellationToken).ConfigureAwait(false))
        .Select(c => c.ObjectId).OfType<Guid>();

    private async Task<IReadOnlyList<string>> ReadImagesAsync(List<Solution> solutions, CancellationToken cancellationToken)
    {
        const string query = "webresourceset?$select=webresourceid,name&$filter=(webresourcetype eq 5 or webresourcetype eq 6 or webresourcetype eq 7)";
        var ids = new HashSet<Guid>();
        foreach (var solution in solutions)
        {
            ids.UnionWith(await ComponentsAsync(solution, SolutionComponents.WebResource, cancellationToken).ConfigureAwait(false));
        }

        var images = await client.GetCollectionAsync<ImageRecord>(query, cancellationToken).ConfigureAwait(false);
        return [.. images.Where(i => solutions.Count == 0 || ids.Contains(i.Id)).Select(i => i.Name).Distinct().Order(StringComparer.Ordinal)];
    }

    private async Task<TableRecord[]> ReadTablesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
        await MapAsync(
            [.. names.Order(StringComparer.Ordinal)],
            async (name, token) =>
            {
                var path = $"EntityDefinitions(LogicalName='{name}')";
                var table = await client.GetAsync<TableRecord>(
                    $"{path}?$select=MetadataId,LogicalName,SchemaName,EntitySetName,PrimaryIdAttribute,IsCustomizable"
                    + $"&$expand=OneToManyRelationships($select={OneToMany}),ManyToOneRelationships($select={OneToMany}),ManyToManyRelationships($select={ManyToMany})",
                    token).ConfigureAwait(false);
                table.Columns = await client.GetCollectionAsync<ColumnRecord>(
                    $"{path}/Attributes?$select=LogicalName,AttributeType,AttributeTypeName,AttributeOf,IsValidForCreate,IsValidForUpdate", token).ConfigureAwait(false);
                var columns = table.Columns.ToDictionary(c => c.LogicalName);

                // targets and options belong to subtypes of a column, which are read one by one
                if (table.Columns.Any(c => c.Type is "Lookup" or "PartyList" or "Customer" or "Owner"))
                {
                    foreach (var lookup in await client.GetCollectionAsync<ColumnRecord>(
                        $"{path}/Attributes/Microsoft.Dynamics.CRM.LookupAttributeMetadata?$select=LogicalName,Targets", token).ConfigureAwait(false))
                    {
                        columns[lookup.LogicalName].Targets = lookup.Targets;
                    }
                }

                foreach (var (type, subtype) in new[] { ("Picklist", "Picklist"), ("State", "State"), ("Status", "Status"), ("Virtual", "MultiSelectPicklist") })
                {
                    if (table.Columns.Any(c => c.Type == type && (type != "Virtual" || c.TypeName?.Value == "MultiSelectPicklistType")))
                    {
                        foreach (var choice in await client.GetCollectionAsync<ColumnRecord>(
                            $"{path}/Attributes/Microsoft.Dynamics.CRM.{subtype}AttributeMetadata?$select=LogicalName&$expand=OptionSet($select=Name,Options)", token).ConfigureAwait(false))
                        {
                            columns[choice.LogicalName].OptionSet = choice.OptionSet;
                        }
                    }
                }

                return table;
            },
            cancellationToken).ConfigureAwait(false);

    private async Task<IReadOnlyList<FormSource>> ReadFormsAsync(IReadOnlyList<string> tables, LabelLanguages languages, CancellationToken cancellationToken)
    {
        // nobody can open an inactive form, and it could take the name of an active one
        var forms = (await MapAsync(
            [.. tables.Chunk(FilterValues)],
            async (names, token) => await client.GetCollectionAsync<FormRecord>(
                $"systemforms?$select=formid,name,type,objecttypecode,formxml&$filter=formactivationstate eq 1 and ({string.Join(" or ", names.Select(n => $"objecttypecode eq '{n}'"))})", token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false)).SelectMany(page => page).Where(f => f.FormXml is not null).ToList();
        if (languages.Provisioned.Count == 1)
        {
            return [.. forms.Select(f => f.ToSource(f.Name))];
        }

        // Dataverse returns the name in the language of the user, whatever the request asks for
        return await MapAsync(
            forms,
            async (form, token) =>
            {
                var record = Uri.EscapeDataString($$"""{"@odata.id":"systemforms({{form.Id}})"}""");
                var labels = await client.GetAsync<LocLabelsRecord>(
                    $"RetrieveLocLabels(EntityMoniker=@m,AttributeName=@a,IncludeUnpublished=@u)?@m={record}&@a='name'&@u=false", token).ConfigureAwait(false);
                return form.ToSource(Pick(labels.Label, languages) ?? form.Name);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<TResult[]> MapAsync<T, TResult>(IReadOnlyList<T> items, Func<T, CancellationToken, Task<TResult>> map, CancellationToken cancellationToken)
    {
        var results = new TResult[items.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, items.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken },
            async (i, token) => results[i] = await map(items[i], token).ConfigureAwait(false)).ConfigureAwait(false);
        return results;
    }

    private sealed class LocaleIdsRecord
    {
        [JsonPropertyName("LocaleIds")]
        public List<int> LocaleIds { get; set; } = [];
    }

    private sealed class ComponentRecord
    {
        [JsonPropertyName("objectid")]
        public Guid? ObjectId { get; set; }
    }

    private sealed class ProcessRecord
    {
        [JsonPropertyName("clientdata")]
        public string? ClientData { get; set; }
    }

    private sealed class ImageRecord
    {
        [JsonPropertyName("webresourceid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }

    private sealed class LocLabelsRecord
    {
        [JsonPropertyName("Label")]
        public LabelRecord? Label { get; set; }
    }

    private sealed class FormRecord
    {
        [JsonPropertyName("formid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public int Type { get; set; }

        [JsonPropertyName("objecttypecode")]
        public string Table { get; set; } = string.Empty;

        [JsonPropertyName("formxml")]
        public string? FormXml { get; set; }

        internal FormSource ToSource(string name) => new(Id, Table, Type, name, FormXml!);
    }

    private sealed class TableRecord
    {
        [JsonPropertyName("MetadataId")]
        public Guid MetadataId { get; set; }

        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("EntitySetName")]
        public string? EntitySetName { get; set; }

        [JsonPropertyName("PrimaryIdAttribute")]
        public string? PrimaryIdAttribute { get; set; }

        [JsonPropertyName("IsCustomizable")]
        public ManagedPropertyRecord? IsCustomizable { get; set; }

        [JsonPropertyName("OneToManyRelationships")]
        public List<RelationshipRecord> OneToMany { get; set; } = [];

        [JsonPropertyName("ManyToOneRelationships")]
        public List<RelationshipRecord> ManyToOne { get; set; } = [];

        [JsonPropertyName("ManyToManyRelationships")]
        public List<ManyToManyRecord> ManyToMany { get; set; } = [];

        [JsonIgnore]
        public IReadOnlyList<ColumnRecord> Columns { get; set; } = [];
    }

    private sealed class RelationshipRecord
    {
        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("ReferencedEntity")]
        public string Referenced { get; set; } = string.Empty;

        [JsonPropertyName("ReferencingEntity")]
        public string Referencing { get; set; } = string.Empty;

        [JsonPropertyName("ReferencedAttribute")]
        public string ReferencedColumn { get; set; } = string.Empty;

        [JsonPropertyName("ReferencingAttribute")]
        public string ReferencingColumn { get; set; } = string.Empty;

        [JsonPropertyName("ReferencedEntityNavigationPropertyName")]
        public string? ReferencedProperty { get; set; }

        [JsonPropertyName("ReferencingEntityNavigationPropertyName")]
        public string? ReferencingProperty { get; set; }
    }

    private sealed class ManyToManyRecord
    {
        [JsonPropertyName("SchemaName")]
        public string SchemaName { get; set; } = string.Empty;

        [JsonPropertyName("Entity1LogicalName")]
        public string Entity1 { get; set; } = string.Empty;

        [JsonPropertyName("Entity2LogicalName")]
        public string Entity2 { get; set; } = string.Empty;

        [JsonPropertyName("IntersectEntityName")]
        public string Intersect { get; set; } = string.Empty;

        [JsonPropertyName("Entity1NavigationPropertyName")]
        public string? Entity1Property { get; set; }

        [JsonPropertyName("Entity2NavigationPropertyName")]
        public string? Entity2Property { get; set; }
    }

    private sealed class ColumnRecord
    {
        [JsonPropertyName("LogicalName")]
        public string LogicalName { get; set; } = string.Empty;

        [JsonPropertyName("AttributeType")]
        public string? Type { get; set; }

        [JsonPropertyName("AttributeTypeName")]
        public ValueRecord? TypeName { get; set; }

        [JsonPropertyName("AttributeOf")]
        public string? AttributeOf { get; set; }

        [JsonPropertyName("IsValidForCreate")]
        public bool IsValidForCreate { get; set; }

        [JsonPropertyName("IsValidForUpdate")]
        public bool IsValidForUpdate { get; set; }

        [JsonPropertyName("Targets")]
        public List<string>? Targets { get; set; }

        [JsonPropertyName("OptionSet")]
        public OptionSetRecord? OptionSet { get; set; }
    }

    private sealed class OptionSetRecord
    {
        [JsonPropertyName("Name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("Options")]
        public List<OptionRecord> Options { get; set; } = [];
    }

    private sealed class OptionRecord
    {
        [JsonPropertyName("Value")]
        public int Value { get; set; }

        [JsonPropertyName("Label")]
        public LabelRecord? Label { get; set; }
    }
}
