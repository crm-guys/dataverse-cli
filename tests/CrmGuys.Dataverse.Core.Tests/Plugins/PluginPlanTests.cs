using System.Text.Json;
using CrmGuys.Dataverse.Core.Plugins;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Tests.Support;

namespace CrmGuys.Dataverse.Core.Tests.Plugins;

public sealed class PluginPlanTests
{
    private const string Type = "Contoso.AccountPlugin";

    private static readonly byte[] Content = [1, 2, 3];
    private static readonly Guid AssemblyId = Guid.NewGuid();
    private static readonly Guid TypeId = Guid.NewGuid();
    private static readonly Guid Message = Guid.NewGuid();

    [Fact]
    public void A_new_assembly_is_created_with_everything_it_declares()
    {
        var step = Step() with { Images = [new PluginImage("Before", "Before", 0, ["name"])] };
        var plan = Plan(Local(step), null);

        Assert.Equal(
            [(PluginAction.Create, PluginPart.Assembly), (PluginAction.Create, PluginPart.Type), (PluginAction.Create, PluginPart.Step), (PluginAction.Create, PluginPart.Image)],
            plan.Changes.Select(c => (c.Action, c.Kind)));
        Assert.Equal(["pluginassemblies", "plugintypes", "sdkmessageprocessingsteps", "sdkmessageprocessingstepimages"], plan.Operations.Select(o => o.Path));
        Assert.Equal(["contoso_core", null, "contoso_core", null], plan.Operations.Select(o => o.Solution));
        Assert.Equal("Target", Body(plan.Operations[3]).GetProperty("messagepropertyname").GetString());
    }

    [Fact]
    public void A_matching_registration_needs_no_change()
    {
        var plan = Plan(Local(Step()), Registered(Step()));

        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Operations);
        Assert.Empty(plan.Kept);
    }

    [Fact]
    public void The_order_and_case_of_filter_columns_do_not_matter()
    {
        var plan = Plan(Local(Step() with { FilterColumns = ["name", "fax"] }), Registered(Step() with { FilterColumns = ["Fax", "name"] }));

        Assert.Empty(plan.Changes);
    }

    [Fact]
    public void Only_changed_properties_of_a_step_are_written()
    {
        var plan = Plan(Local(Step() with { Rank = 9 }), Registered(Step() with { RunAsUser = Guid.NewGuid() }));

        Assert.Equal(["rank", "runAsUser"], Assert.Single(plan.Changes).Changed);
        var body = Body(Assert.Single(plan.Operations));
        Assert.Equal(["rank", "impersonatinguserid@odata.bind"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("impersonatinguserid@odata.bind").ValueKind);
    }

    [Fact]
    public void Sync_deletes_a_removed_class_before_it_uploads_the_assembly()
    {
        var old = Step("Contoso.OldPlugin");
        var plan = Plan(Local([4], Step()), Registered(Step(), old));

        Assert.Equal(
            [(PluginAction.Delete, PluginPart.Step), (PluginAction.Delete, PluginPart.Type), (PluginAction.Update, PluginPart.Assembly)],
            plan.Changes.Select(c => (c.Action, c.Kind)));
    }

    [Fact]
    public void Another_stage_is_another_step()
    {
        var plan = Plan(Local(Step() with { Stage = PluginStep.PreOperation }), Registered(Step()));

        Assert.Equal([PluginAction.Delete, PluginAction.Create], plan.Changes.Select(c => c.Action));
    }

    [Fact]
    public void Add_keeps_what_the_assembly_no_longer_declares()
    {
        var registered = Registered(Step() with { Images = [new PluginImage("Before", "Before", 0, [])] }, Step() with { Message = "Create" });
        var plan = Plan(Local(Step()), registered, PluginDeployMode.Add);

        Assert.Empty(plan.Changes);
        Assert.Equal([(PluginPart.Step, KeptReason.AddMode), (PluginPart.Image, KeptReason.AddMode)], plan.Kept.Select(k => (k.Kind, k.Reason)));
    }

    [Fact]
    public void Add_refuses_an_assembly_without_a_registered_class()
    {
        var error = Assert.Throws<SchemaConflictException>(() => Plan(Local([4], Step()), Registered(Step(), Step("Contoso.OldPlugin")), PluginDeployMode.Add));

        Assert.Contains("Contoso.OldPlugin", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Delete_only_deletes()
    {
        var local = Local([4], Step() with { Rank = 9 }, Step() with { Message = "Delete" });
        var plan = Plan(local, Registered(Step(), Step() with { Message = "Create" }), PluginDeployMode.Delete);

        var change = Assert.Single(plan.Changes);
        Assert.Equal((PluginAction.Delete, PluginPart.Step), (change.Action, change.Kind));
        Assert.Contains("Create", change.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void A_step_outside_the_solution_stays()
    {
        var registered = Registered(Step(), Step() with { Message = "Create" });
        var plan = Plan(Local(Step()), registered, outside: registered.Steps[1].Id);

        Assert.Empty(plan.Changes);
        Assert.Equal(KeptReason.OutsideSolution, Assert.Single(plan.Kept).Reason);
    }

    [Fact]
    public void A_step_outside_the_solution_blocks_the_removal_of_its_class()
    {
        var registered = Registered(Step(), Step("Contoso.OldPlugin"));

        var error = Assert.Throws<SchemaConflictException>(() => Plan(Local([4], Step()), registered, outside: registered.Steps[1].Id));

        Assert.Contains("not in solution 'contoso_core'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Steps_of_a_class_without_declarations_stay()
    {
        var local = Local(Step()) with { ClassNames = new HashSet<string> { Type, "Contoso.ManualPlugin" } };
        var plan = Plan(local, Registered(Step(), Step("Contoso.ManualPlugin")));

        Assert.Empty(plan.Changes);
        Assert.Equal(KeptReason.NoDeclarations, Assert.Single(plan.Kept).Reason);
    }

    [Fact]
    public void A_matching_step_outside_the_solution_is_added_to_it()
    {
        var registered = Registered(Step());
        var plan = Plan(Local(Step()), registered, outside: registered.Steps[0].Id);

        Assert.Equal(PluginAction.AddToSolution, Assert.Single(plan.Changes).Action);
        Assert.Equal("contoso_core", Assert.Single(plan.Operations).Solution);
    }

    [Fact]
    public void A_managed_assembly_is_refused()
    {
        Assert.Throws<SchemaConflictException>(() => Plan(Local(Step()), Registered(Step()) with { IsManaged = true }));
    }

    [Fact]
    public void An_image_update_names_its_step()
    {
        var registered = Registered(Step() with { Images = [new PluginImage("Before", "Old", 0, [])] });
        var plan = Plan(Local(Step() with { Images = [new PluginImage("Before", "New", 0, [])] }), registered);

        Assert.Equal(["alias"], Assert.Single(plan.Changes).Changed);
        Assert.Equal(
            $"/sdkmessageprocessingsteps({registered.Steps[0].Id})",
            Body(Assert.Single(plan.Operations)).GetProperty("sdkmessageprocessingstepid@odata.bind").GetString());
    }

    [Fact]
    public void A_fixed_property_of_a_custom_api_recreates_it_with_its_parameters()
    {
        var parameter = new CustomApiParameter("Amount", "Amount", "Amount", null, 7, null, false, false);
        var api = Api() with { RequestParameters = [parameter] };
        var plan = Plan(LocalApi(api with { IsFunction = true }), RegisteredApi(api));

        Assert.Equal([HttpMethod.Delete, HttpMethod.Post, HttpMethod.Post], plan.Operations.Select(o => o.Method));
        Assert.Equal([(PluginAction.Recreate, PluginPart.CustomApi), (PluginAction.Create, PluginPart.RequestParameter)], plan.Changes.Select(c => (c.Action, c.Kind)));
        Assert.Equal("cts_sum", Body(plan.Operations[1]).GetProperty("uniquename").GetString());
    }

    [Fact]
    public void Other_properties_of_a_custom_api_are_updated_in_place()
    {
        var plan = Plan(LocalApi(Api() with { DisplayName = "Total" }), RegisteredApi(Api() with { Description = "Set by hand" }));

        Assert.Equal(["displayName"], Assert.Single(plan.Changes).Changed);
        Assert.Equal(HttpMethod.Patch, Assert.Single(plan.Operations).Method);
    }

    [Fact]
    public void A_custom_api_of_another_assembly_is_refused()
    {
        var registered = RegisteredApi(Api());
        registered = registered with { CustomApis = [registered.CustomApis[0] with { TypeId = Guid.NewGuid(), TypeName = "Fabrikam.Sum" }] };

        Assert.Throws<SchemaConflictException>(() => Plan(LocalApi(Api()), registered));
    }

    [Theory]
    [InlineData("Update", PluginStep.PreOperation, true, 0, "asynchronous")]
    [InlineData("Create", PluginStep.PostOperation, false, 0, "no pre-image")]
    [InlineData("Delete", PluginStep.PostOperation, false, 1, "no post-image")]
    [InlineData("Update", PluginStep.PreOperation, false, 1, "post-operation")]
    [InlineData("Retrieve", PluginStep.PostOperation, false, 0, "supports no images")]
    [InlineData("Update", 30, false, 0, "stage 30")]
    public void Invalid_steps_are_input_errors(string message, int stage, bool isAsync, int image, string expected)
    {
        var step = Step() with { Message = message, Stage = stage, IsAsync = isAsync, Images = [new PluginImage("Image", "Image", image, [])] };

        Assert.Contains(expected, Assert.Throws<InputException>(() => PluginRules.Validate(Local(step))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_step_twice_is_an_input_error()
    {
        var error = Assert.Throws<InputException>(() => PluginRules.Validate(Local(Step(), Step() with { Rank = 2 })));

        Assert.Contains("declared 2 times", error.Message, StringComparison.Ordinal);
    }

    private static PluginStep Step(string type = Type) => new()
    {
        TypeName = type,
        Message = "Update",
        Table = "account",
        Stage = PluginStep.PostOperation,
        Name = $"{type} step",
    };

    private static CustomApi Api() => new() { UniqueName = "sum", Name = "sum", DisplayName = "Sum" };

    private static PluginAssembly Local(params PluginStep[] steps) => Local(Content, steps);

    private static PluginAssembly Local(byte[] content, params PluginStep[] steps)
    {
        // names tell steps apart in the assertions, as the reader's names do
        var named = steps.Select(Named).GroupBy(s => s.TypeName).Select(g => new PluginType(g.Key, [.. g], null)).ToList();
        return new("Contoso.Plugins", "1.0.0.0", "neutral", "0123456789abcdef", content, named.Select(t => t.Name).ToHashSet(), named);
    }

    private static PluginAssembly LocalApi(CustomApi api) => Local() with
    {
        ClassNames = new HashSet<string> { Type },
        Types = [new PluginType(Type, [], api)],
    };

    private static RegisteredAssembly Registered(params PluginStep[] steps)
    {
        var types = steps.Select(s => s.TypeName).Distinct().Select(t => new RegisteredType(t == Type ? TypeId : Guid.NewGuid(), t)).ToList();
        return new(
            AssemblyId,
            "Contoso.Plugins",
            "1.0.0.0",
            false,
            types,
            [.. steps.Select(s => new RegisteredStep(Guid.NewGuid(), false, true, Named(s), [.. s.Images.Select(i => new RegisteredImage(Guid.NewGuid(), i))]))],
            [])
        {
            Content = Content,
        };
    }

    private static RegisteredAssembly RegisteredApi(CustomApi api) => Registered() with
    {
        Types = [new RegisteredType(TypeId, Type)],
        CustomApis =
        [
            new(
                Guid.NewGuid(),
                false,
                TypeId,
                Type,
                api with { UniqueName = $"cts_{api.UniqueName}" },
                [.. api.RequestParameters.Select(p => new RegisteredParameter(Guid.NewGuid(), p))],
                []),
        ],
    };

    private static PluginStep Named(PluginStep step) =>
        step with { Name = PluginStep.CreateName(step.TypeName, step.IsAsync, step.Stage, step.Message, step.Table) };

    private static PluginPlan Plan(PluginAssembly local, RegisteredAssembly? registered, PluginDeployMode mode = PluginDeployMode.Sync, Guid? outside = null)
    {
        var components = new HashSet<Guid> { AssemblyId };
        components.UnionWith(registered?.Steps.Select(s => s.Id) ?? []);
        components.UnionWith(registered?.CustomApis.SelectMany(a => a.RequestParameters.Select(p => p.Id).Append(a.Id)) ?? []);
        if (outside is { } id)
        {
            components.Remove(id);
        }

        var messages = local.Types.SelectMany(t => t.Steps).ToDictionary(StepKey.Of, _ => (Message, (Guid?)null));
        return PluginPlan.Create(local, registered, new PluginPlanContext(SchemaFixtures.Solution, components, [], messages), mode);
    }

    private static JsonElement Body(Core.WebApi.ChangeSetOperation operation) => JsonSerializer.SerializeToElement(operation.Body);
}
