using System.Net;
using System.Text.Json;
using CrmGuys.Dataverse.Core.Columns;
using CrmGuys.Dataverse.Core.Labels;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Choices;
using CrmGuys.Dataverse.Core.Tests.Support;
using CrmGuys.Dataverse.Core.Tests.Tables;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Tests.Columns;

public sealed class ColumnServiceTests : IDisposable
{
    private const string TableId = "33333333-3333-3333-3333-333333333333";
    private const string ColumnId = "66666666-6666-6666-6666-666666666666";
    private const string AccountId = "77777777-7777-7777-7777-777777777777";
    private const string ContactId = "88888888-8888-8888-8888-888888888888";

    private static readonly LabelText Name = LabelText.Parse("Field|1031=Feld");

    private readonly WebApiHarness _api = new();

    public void Dispose() => _api.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Page(params string[] items) => TableServiceTests.Page(items);

    private static string AttributeJson(string type) =>
        $$"""{ "LogicalName": "cts_field", "SchemaName": "cts_field", "MetadataId": "{{ColumnId}}", "AttributeTypeName": { "Value": "{{type}}" } }""";

    private static JsonElement Body(RecordedRequest request) => JsonDocument.Parse(request.Body!).RootElement;

    private static void AssertShell(RecordedRequest request, string tableId)
    {
        Assert.EndsWith("/AddSolutionComponent", request.Uri.AbsolutePath, StringComparison.Ordinal);
        var body = Body(request);
        Assert.Equal(tableId, body.GetProperty("ComponentId").GetString());
        Assert.Equal(1, body.GetProperty("ComponentType").GetInt32());
        Assert.Equal("contoso_core", body.GetProperty("SolutionUniqueName").GetString());
        Assert.False(body.GetProperty("AddRequiredComponents").GetBoolean());
        Assert.True(body.GetProperty("DoNotIncludeSubcomponents").GetBoolean());
        Assert.Equal(0, body.GetProperty("IncludedComponentSettingsValues").GetArrayLength());
    }

    // Answers whether the solution holds a table and, when it does not, the request that adds it as a shell.
    private void RespondTable(bool inSolution)
    {
        if (inSolution)
        {
            _api.Handler.Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }"""));
        }
        else
        {
            _api.Handler.Respond(HttpStatusCode.OK, Page()).Respond(HttpStatusCode.OK, "{}");
        }
    }

    private void RespondCreated(string collection) =>
        _api.Handler.Respond(
            HttpStatusCode.NoContent,
            configure: r => r.Headers.Add("OData-EntityId", $"https://contoso.crm4.dynamics.com/api/data/v9.2/{collection}({ColumnId})"));

    private async Task<(SchemaChange<Column> Change, JsonElement Body)> AddAttributeAsync(NewColumn column)
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson())).Respond(HttpStatusCode.OK, Page());
        RespondTable(inSolution: true);
        RespondCreated("Attributes");

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", column, SchemaFixtures.Context(), Ct);

        Assert.Empty(change.TablesAddedToSolution);
        Assert.Single(_api.Handler.Requests, r => r.Method == HttpMethod.Post);
        var post = _api.Handler.Requests[^1];
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.EndsWith($"EntityDefinitions({TableId})/Attributes", post.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", post.Header("MSCRM.SolutionUniqueName"));
        return (change, JsonDocument.Parse(post.Body!).RootElement);
    }

    [Fact]
    public async Task A_text_column_has_its_length_labels_and_required_level()
    {
        var (change, body) = await AddAttributeAsync(new NewTextColumn("cts_field", Name)
        {
            MaxLength = 250,
            RequiredLevel = RequiredLevel.Required,
            Description = LabelText.Of("A field"),
        });

        Assert.True(change.Created);
        Assert.Equal(new Column("cts_project", "cts_field", "cts_field", "text", Guid.Parse(ColumnId)), change.Component);
        Assert.Equal("Microsoft.Dynamics.CRM.StringAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("cts_field", body.GetProperty("SchemaName").GetString());
        Assert.Equal(250, body.GetProperty("MaxLength").GetInt32());
        Assert.Equal("ApplicationRequired", body.GetProperty("RequiredLevel").GetProperty("Value").GetString());
        Assert.Equal(2, body.GetProperty("DisplayName").GetProperty("LocalizedLabels").GetArrayLength());
        Assert.Equal("A field", body.GetProperty("Description").GetProperty("LocalizedLabels")[0].GetProperty("Label").GetString());
        Assert.Contains(
            "$filter=LogicalName eq 'cts_field'",
            Uri.UnescapeDataString(_api.Handler.Requests[1].Uri.Query),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_memo_column_is_a_text_area()
    {
        var (_, body) = await AddAttributeAsync(new NewMemoColumn("cts_field", Name) { MaxLength = 10000 });

        Assert.Equal("Microsoft.Dynamics.CRM.MemoAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("TextArea", body.GetProperty("Format").GetString());
        Assert.Equal(10000, body.GetProperty("MaxLength").GetInt32());
    }

    [Fact]
    public async Task An_integer_column_has_its_range()
    {
        var (_, body) = await AddAttributeAsync(new NewIntegerColumn("cts_field", Name) { MinValue = 0, MaxValue = 10 });

        Assert.Equal("Microsoft.Dynamics.CRM.IntegerAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal(0, body.GetProperty("MinValue").GetInt32());
        Assert.Equal(10, body.GetProperty("MaxValue").GetInt32());
    }

    [Fact]
    public async Task A_decimal_column_has_its_precision_and_range()
    {
        var (_, body) = await AddAttributeAsync(new NewDecimalColumn("cts_field", Name) { Precision = 4 });

        Assert.Equal("Microsoft.Dynamics.CRM.DecimalAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal(4, body.GetProperty("Precision").GetInt32());
        Assert.Equal(-100_000_000_000m, body.GetProperty("MinValue").GetDecimal());
        Assert.Equal(100_000_000_000m, body.GetProperty("MaxValue").GetDecimal());
    }

    [Fact]
    public async Task A_boolean_column_has_its_option_labels()
    {
        var (_, body) = await AddAttributeAsync(new NewBooleanColumn("cts_field", Name, LabelText.Parse("Yes|1031=Ja"), LabelText.Parse("No|1031=Nein")));

        var options = body.GetProperty("OptionSet");
        Assert.Equal("Microsoft.Dynamics.CRM.BooleanAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal(1, options.GetProperty("TrueOption").GetProperty("Value").GetInt32());
        Assert.Equal(0, options.GetProperty("FalseOption").GetProperty("Value").GetInt32());
        Assert.Equal(2, options.GetProperty("TrueOption").GetProperty("Label").GetProperty("LocalizedLabels").GetArrayLength());
        Assert.False(body.GetProperty("DefaultValue").GetBoolean());
    }

    [Fact]
    public async Task A_date_column_stores_dates_without_time_zone_conversion()
    {
        var (_, body) = await AddAttributeAsync(new NewDateColumn("cts_field", Name));

        Assert.Equal("DateOnly", body.GetProperty("Format").GetString());
        Assert.Equal("DateOnly", body.GetProperty("DateTimeBehavior").GetProperty("Value").GetString());
    }

    [Theory]
    [InlineData(false, "UserLocal")]
    [InlineData(true, "TimeZoneIndependent")]
    public async Task A_datetime_column_has_its_behavior(bool independent, string behavior)
    {
        var (change, body) = await AddAttributeAsync(new NewDateTimeColumn("cts_field", Name) { TimeZoneIndependent = independent });

        Assert.Equal("datetime", change.Component.Kind);
        Assert.Equal("DateAndTime", body.GetProperty("Format").GetString());
        Assert.Equal(behavior, body.GetProperty("DateTimeBehavior").GetProperty("Value").GetString());
    }

    [Fact]
    public async Task A_choice_column_numbers_local_options_from_the_option_value_prefix()
    {
        var (_, body) = await AddAttributeAsync(new NewChoiceColumn("cts_field", Name) { Options = [LabelText.Of("Open"), LabelText.Of("Closed")] });

        var options = body.GetProperty("OptionSet");
        Assert.Equal("Microsoft.Dynamics.CRM.PicklistAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.False(options.GetProperty("IsGlobal").GetBoolean());
        Assert.Equal([123450000, 123450001], options.GetProperty("Options").EnumerateArray().Select(o => o.GetProperty("Value").GetInt32()));
    }

    [Fact]
    public async Task A_multichoice_column_binds_a_global_choice()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, ChoiceServiceTests.ChoiceJson());
        RespondTable(inSolution: true);
        RespondCreated("Attributes");

        await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewMultiChoiceColumn("cts_field", Name) { GlobalChoice = "cts_priority" }, SchemaFixtures.Context(), Ct);

        var body = Body(_api.Handler.Requests[^1]);
        Assert.Equal("Microsoft.Dynamics.CRM.MultiSelectPicklistAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("/GlobalOptionSetDefinitions(55555555-5555-5555-5555-555555555555)", body.GetProperty("GlobalOptionSet@odata.bind").GetString());
        Assert.False(body.TryGetProperty("OptionSet", out _));
    }

    [Fact]
    public async Task An_image_column_has_its_size()
    {
        var (_, body) = await AddAttributeAsync(new NewImageColumn("cts_field", Name) { MaxSizeInKb = 512, CanStoreFullImage = true });

        Assert.Equal("Microsoft.Dynamics.CRM.ImageAttributeMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal(512, body.GetProperty("MaxSizeInKB").GetInt32());
        Assert.True(body.GetProperty("CanStoreFullImage").GetBoolean());
    }

    [Fact]
    public async Task A_lookup_column_is_created_with_a_relationship_to_the_targets_primary_key()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("activitypointer", custom: false, id: AccountId)
                .Replace("activitypointerid", "activityid", StringComparison.Ordinal)));
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        RespondCreated("RelationshipDefinitions");
        _api.Handler.Respond(HttpStatusCode.OK, Page(AttributeJson("LookupType")));

        var change = await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "activitypointer"), SchemaFixtures.Context(), Ct);

        Assert.Equal(Guid.Parse(ColumnId), change.Component.MetadataId);
        Assert.Empty(change.TablesAddedToSolution);
        var post = _api.Handler.Requests[5];
        Assert.EndsWith("/RelationshipDefinitions", post.Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", post.Header("MSCRM.SolutionUniqueName"));
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal("Microsoft.Dynamics.CRM.OneToManyRelationshipMetadata", body.GetProperty("@odata.type").GetString());
        Assert.Equal("cts_field_cts_project", body.GetProperty("SchemaName").GetString());
        Assert.Equal("activitypointer", body.GetProperty("ReferencedEntity").GetString());
        Assert.Equal("activityid", body.GetProperty("ReferencedAttribute").GetString());
        Assert.Equal("cts_project", body.GetProperty("ReferencingEntity").GetString());
        Assert.Equal("RemoveLink", body.GetProperty("CascadeConfiguration").GetProperty("Delete").GetString());
        Assert.Equal("UseCollectionName", body.GetProperty("AssociatedMenuConfiguration").GetProperty("Behavior").GetString());
        Assert.False(body.GetProperty("AssociatedMenuConfiguration").TryGetProperty("Label", out _));
        var lookup = body.GetProperty("Lookup");
        Assert.Equal("Microsoft.Dynamics.CRM.LookupAttributeMetadata", lookup.GetProperty("@odata.type").GetString());
        Assert.Equal("cts_field", lookup.GetProperty("SchemaName").GetString());
    }

    [Fact]
    public async Task A_customer_column_is_created_with_the_customer_relationships_action()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false, id: AccountId)))
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("contact", custom: false, id: ContactId)));
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "RelationshipIds": [], "AttributeId": "{{ColumnId}}" }""");

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", new NewCustomerColumn("cts_field", Name), SchemaFixtures.Context(), Ct);

        Assert.Equal(Guid.Parse(ColumnId), change.Component.MetadataId);
        var post = _api.Handler.Requests[7];
        Assert.EndsWith("/CreateCustomerRelationships", post.Uri.AbsolutePath, StringComparison.Ordinal);
        var body = JsonDocument.Parse(post.Body!).RootElement;
        Assert.Equal("contoso_core", body.GetProperty("SolutionUniqueName").GetString());
        Assert.Equal(
            ["cts_field_cts_project_account", "cts_field_cts_project_contact"],
            body.GetProperty("OneToManyRelationships").EnumerateArray().Select(r => r.GetProperty("SchemaName").GetString()));
        Assert.Equal("Microsoft.Dynamics.CRM.ComplexLookupAttributeMetadata", body.GetProperty("Lookup").GetProperty("@odata.type").GetString());
        Assert.Equal("CustomerType", body.GetProperty("Lookup").GetProperty("AttributeTypeName").GetProperty("Value").GetString());
    }

    [Fact]
    public async Task A_polymorphic_column_is_created_with_the_polymorphic_lookup_action()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false, id: AccountId)))
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("cts_site", id: ContactId)));
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "RelationshipIds": [], "AttributeId": "{{ColumnId}}" }""");

        await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewPolymorphicColumn("cts_field", Name, ["account", "cts_site"]), SchemaFixtures.Context(), Ct);

        var post = _api.Handler.Requests[7];
        Assert.EndsWith("/CreatePolymorphicLookupAttribute", post.Uri.AbsolutePath, StringComparison.Ordinal);
        var relationships = JsonDocument.Parse(post.Body!).RootElement.GetProperty("OneToManyRelationships").EnumerateArray().ToList();
        Assert.Equal(["account", "cts_site"], relationships.Select(r => r.GetProperty("ReferencedEntity").GetString()));
        Assert.Equal("cts_siteid", relationships[1].GetProperty("ReferencedAttribute").GetString());
    }

    [Fact]
    public async Task A_table_that_is_not_in_the_solution_goes_in_as_a_shell_before_the_column_is_created()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson())).Respond(HttpStatusCode.OK, Page());
        RespondTable(inSolution: false);
        RespondCreated("Attributes");

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", new NewTextColumn("cts_field", Name), SchemaFixtures.Context(), Ct);

        Assert.True(change.Created);
        Assert.Equal(["cts_project"], change.TablesAddedToSolution);
        var requests = _api.Handler.Requests;
        var query = Uri.UnescapeDataString(requests[2].Uri.Query);
        Assert.Contains(
            $"_solutionid_value eq {SchemaFixtures.SolutionId} and objectid eq {TableId} and componenttype eq 1",
            query,
            StringComparison.Ordinal);
        Assert.DoesNotContain("rootcomponentbehavior", query, StringComparison.Ordinal);
        AssertShell(requests[3], TableId);
        Assert.EndsWith($"EntityDefinitions({TableId})/Attributes", requests[4].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", requests[4].Header("MSCRM.SolutionUniqueName"));
    }

    [Fact]
    public async Task A_lookup_brings_its_table_and_the_target_as_shells_before_the_relationship_is_created()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false, id: AccountId)));
        RespondTable(inSolution: false);
        RespondTable(inSolution: false);
        RespondCreated("RelationshipDefinitions");
        _api.Handler.Respond(HttpStatusCode.OK, Page(AttributeJson("LookupType")));

        var change = await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "account"), SchemaFixtures.Context(), Ct);

        Assert.Equal(["cts_project", "account"], change.TablesAddedToSolution);
        var requests = _api.Handler.Requests;
        Assert.Contains($"objectid eq {AccountId} and componenttype eq 1", Uri.UnescapeDataString(requests[5].Uri.Query), StringComparison.Ordinal);
        AssertShell(requests[4], TableId);
        AssertShell(requests[6], AccountId);
        Assert.EndsWith("/RelationshipDefinitions", requests[7].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal("contoso_core", requests[7].Header("MSCRM.SolutionUniqueName"));
    }

    [Fact]
    public async Task Tables_in_the_solution_already_are_left_as_they_are()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("account", custom: false, id: AccountId)))
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson("contact", custom: false, id: ContactId)));
        RespondTable(inSolution: true);
        RespondTable(inSolution: true);
        RespondTable(inSolution: false);
        _api.Handler.Respond(HttpStatusCode.OK, $$"""{ "RelationshipIds": [], "AttributeId": "{{ColumnId}}" }""");

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", new NewCustomerColumn("cts_field", Name), SchemaFixtures.Context(), Ct);

        Assert.Equal(["contact"], change.TablesAddedToSolution);
        var requests = _api.Handler.Requests;
        Assert.Equal(2, requests.Count(r => r.Method == HttpMethod.Post));
        AssertShell(requests[7], ContactId);
        Assert.EndsWith("/CreateCustomerRelationships", requests[8].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lookup_to_its_own_table_adds_the_table_once()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()));
        RespondTable(inSolution: false);
        RespondCreated("RelationshipDefinitions");
        _api.Handler.Respond(HttpStatusCode.OK, Page(AttributeJson("LookupType")));

        var change = await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "cts_project"), SchemaFixtures.Context(), Ct);

        Assert.Equal(["cts_project"], change.TablesAddedToSolution);
        Assert.Single(_api.Handler.Requests, r => r.Uri.AbsolutePath.EndsWith("/AddSolutionComponent", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_missing_target_table_fails_before_any_table_is_added()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, Page());

        await Assert.ThrowsAsync<DataverseException>(() => new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "cts_missing"), SchemaFixtures.Context(), Ct));
        Assert.Equal(3, _api.Handler.Requests.Count);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task An_existing_column_of_the_same_kind_is_left_unchanged_and_added_to_the_solution()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page(AttributeJson("StringType")))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}");

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", new NewTextColumn("cts_field", Name), SchemaFixtures.Context(), Ct);

        Assert.False(change.Created);
        Assert.True(change.AddedToSolution);
        var query = Uri.UnescapeDataString(_api.Handler.Requests[2].Uri.Query);
        Assert.Contains($"objectid eq {ColumnId} and componenttype eq 2", query, StringComparison.Ordinal);
        Assert.Contains($"objectid eq {TableId} and componenttype eq 1 and rootcomponentbehavior eq 0", query, StringComparison.Ordinal);
        Assert.EndsWith("/AddSolutionComponent", _api.Handler.Requests[3].Uri.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_existing_column_of_a_table_in_the_solution_with_all_subcomponents_is_in_the_solution()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page(AttributeJson("StringType")))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }"""));

        var change = await new ColumnService(_api.CreateClient()).AddAsync("cts_project", new NewTextColumn("cts_field", Name), SchemaFixtures.Context(), Ct);

        Assert.False(change.Created);
        Assert.False(change.AddedToSolution);
        Assert.All(_api.Handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task An_existing_lookup_brings_its_relationship_into_the_solution()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page(AttributeJson("LookupType")))
            .Respond(HttpStatusCode.OK, Page("""{ "solutioncomponentid": "44444444-4444-4444-4444-444444444444" }"""))
            .Respond(HttpStatusCode.OK, Page("""{ "MetadataId": "88888888-8888-8888-8888-888888888888", "SchemaName": "cts_field_cts_project" }"""))
            .Respond(HttpStatusCode.OK, Page())
            .Respond(HttpStatusCode.OK, "{}");

        var change = await new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "account"), SchemaFixtures.Context(), Ct);

        Assert.True(change.AddedToSolution);
        Assert.Contains("ManyToOneRelationships", _api.Handler.Requests[3].Uri.AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("ReferencingAttribute eq 'cts_field'", Uri.UnescapeDataString(_api.Handler.Requests[3].Uri.Query), StringComparison.Ordinal);
        Assert.Contains("componenttype eq 10", Uri.UnescapeDataString(_api.Handler.Requests[4].Uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_existing_column_of_another_kind_is_a_conflict()
    {
        _api.Handler
            .Respond(HttpStatusCode.OK, Page(TableServiceTests.TableJson()))
            .Respond(HttpStatusCode.OK, Page(AttributeJson("StringType")));

        var ex = await Assert.ThrowsAsync<SchemaConflictException>(() => new ColumnService(_api.CreateClient()).AddAsync(
            "cts_project", new NewLookupColumn("cts_field", Name, "account"), SchemaFixtures.Context(), Ct));

        Assert.Contains("StringType", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, _api.Handler.Requests.Count);
    }

    [Fact]
    public async Task A_missing_table_fails_before_anything_is_created()
    {
        _api.Handler.Respond(HttpStatusCode.OK, Page());

        await Assert.ThrowsAsync<DataverseException>(() => new ColumnService(_api.CreateClient()).AddAsync(
            "cts_missing", new NewTextColumn("cts_field", Name), SchemaFixtures.Context(), Ct));
        Assert.Single(_api.Handler.Requests);
    }

    public static TheoryData<NewColumn> InvalidColumns() =>
    [
        new NewTextColumn("cts_Field", Name),
        new NewTextColumn("fab_field", Name),
        new NewTextColumn("cts_field", Name) { MaxLength = 4001 },
        new NewMemoColumn("cts_field", Name) { MaxLength = 0 },
        new NewIntegerColumn("cts_field", Name) { MinValue = 5, MaxValue = 1 },
        new NewDecimalColumn("cts_field", Name) { Precision = 11 },
        new NewDecimalColumn("cts_field", Name) { MaxValue = 100_000_000_001m },
        new NewChoiceColumn("cts_field", Name),
        new NewChoiceColumn("cts_field", Name) { Options = [LabelText.Of("A")], GlobalChoice = "cts_priority" },
        new NewMultiChoiceColumn("cts_field", Name) { Options = [LabelText.Parse("A|1036=B")] },
        new NewImageColumn("cts_field", Name) { MaxSizeInKb = 30721 },
        new NewPolymorphicColumn("cts_field", Name, ["account", "Account"]),
        new NewBooleanColumn("cts_field", Name, LabelText.Of("Yes"), LabelText.Parse("No|1036=Non")),
    ];

    [Theory]
    [MemberData(nameof(InvalidColumns))]
    public async Task Invalid_columns_are_refused_without_sending_anything(NewColumn column)
    {
        var service = new ColumnService(_api.CreateClient());

        await Assert.ThrowsAsync<InputException>(() => service.AddAsync("cts_project", column, SchemaFixtures.Context(), Ct));
        Assert.Empty(_api.Handler.Requests);
    }
}
