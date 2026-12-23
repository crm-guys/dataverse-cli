using System.Security.Cryptography;
using CrmGuys.Dataverse.Core.Schema;
using CrmGuys.Dataverse.Core.Solutions;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>What the plan needs from the environment besides the registered assembly.</summary>
/// <param name="Solution">The solution of the deployment.</param>
/// <param name="Components">The IDs of the components in the solution.</param>
/// <param name="CustomApis">Custom APIs that exist under a declared unique name while the assembly is not registered yet.</param>
/// <param name="Messages">The IDs of the message and of its filter for the table, for every step that is not registered yet.</param>
internal sealed record PluginPlanContext(
    Solution Solution,
    IReadOnlySet<Guid> Components,
    IReadOnlyList<RegisteredCustomApi> CustomApis,
    IReadOnlyDictionary<StepKey, (Guid Message, Guid? Filter)> Messages);

/// <summary>Compares an assembly with its registration and collects the writes that align them.</summary>
internal sealed class PluginPlan
{
    private const int AssemblyComponent = 91;

    private readonly PluginAssembly _local;
    private readonly RegisteredAssembly? _registered;
    private readonly PluginPlanContext _context;
    private readonly PluginDeployMode _mode;
    private readonly List<(Phase Phase, PluginChange? Change, ChangeSetOperation Operation)> _steps = [];
    private readonly List<KeptRegistration> _kept = [];
    private readonly Dictionary<string, Guid> _typeIds;

    private PluginPlan(PluginAssembly local, RegisteredAssembly? registered, PluginPlanContext context, PluginDeployMode mode)
    {
        _local = local;
        _registered = registered;
        _context = context;
        _mode = mode;
        _typeIds = registered?.Types.ToDictionary(t => t.Name, t => t.Id, StringComparer.Ordinal) ?? [];
    }

    // Dataverse refuses an assembly that lacks a registered class, and a class it does not contain:
    // deletions come before the upload, new registrations after it.
    private enum Phase
    {
        DeleteSteps,
        DeleteApis,
        DeleteTypes,
        Assembly,
        Types,
        Steps,
        Images,
        Apis,
        Parameters,
    }

    /// <summary>Gets the changes, in the order they are made.</summary>
    internal IReadOnlyList<PluginChange> Changes => [.. _steps.OrderBy(s => s.Phase).Select(s => s.Change).OfType<PluginChange>()];

    /// <summary>Gets the writes, in the order Dataverse needs them.</summary>
    internal IReadOnlyList<ChangeSetOperation> Operations => [.. _steps.OrderBy(s => s.Phase).Select(s => s.Operation)];

    /// <summary>Gets what stays although the assembly does not declare it.</summary>
    internal IReadOnlyList<KeptRegistration> Kept => _kept;

    /// <summary>Creates the plan.</summary>
    /// <param name="local">The assembly, with valid registrations.</param>
    /// <param name="registered">Its registration, or <see langword="null"/> when it is not registered.</param>
    /// <param name="context">What else is known about the environment.</param>
    /// <param name="mode">What the deployment does.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="SchemaConflictException">The environment holds something the deployment must not or cannot change.</exception>
    internal static PluginPlan Create(PluginAssembly local, RegisteredAssembly? registered, PluginPlanContext context, PluginDeployMode mode)
    {
        var plan = new PluginPlan(local, registered, context, mode);
        plan.CheckAssembly();
        if (registered is not null)
        {
            plan.RemoveObsolete(registered);
        }

        if (mode != PluginDeployMode.Delete)
        {
            plan.WriteAssembly();
        }

        plan.WriteSteps();
        plan.WriteCustomApis();
        return plan;
    }

    /// <summary>Pairs the declared steps with the registered ones.</summary>
    /// <param name="local">The assembly.</param>
    /// <param name="registered">Its registration, if any.</param>
    /// <returns>Every declared step with its registration, or without one when it is new.</returns>
    internal static IReadOnlyList<(PluginStep Local, RegisteredStep? Registered)> Match(PluginAssembly local, RegisteredAssembly? registered)
    {
        var existing = (registered?.Steps ?? []).ToLookup(s => StepKey.Of(s.Step));
        return
        [
            .. local.Types.SelectMany(t => t.Steps).Select(step => (
                step,
                existing[StepKey.Of(step)].OrderByDescending(s => s.Step.Name == step.Name).ThenBy(s => s.Id).FirstOrDefault())),
        ];
    }

    private void CheckAssembly()
    {
        if (_registered is null)
        {
            return;
        }

        if (_registered.IsManaged)
        {
            throw new SchemaConflictException($"Assembly '{_local.Name}' belongs to a managed solution; dv deploys only to unmanaged ones.");
        }

        if (_registered.IsInPackage)
        {
            throw new SchemaConflictException($"Assembly '{_local.Name}' was deployed as part of a plugin package, which dv does not support yet.");
        }

        var missing = _registered.Types.Where(t => !_local.ClassNames.Contains(t.Name)).Select(t => t.Name).ToList();
        if (_mode == PluginDeployMode.Add && missing.Count > 0)
        {
            throw new SchemaConflictException(
                $"The assembly no longer contains {string.Join(", ", missing)}, still registered in the environment. "
                + "Dataverse refuses such an assembly while the class is registered, and mode 'add' deletes nothing. Use mode 'sync'.");
        }
    }

    private void RemoveObsolete(RegisteredAssembly registered)
    {
        var matched = Match(_local, registered).Select(m => m.Registered?.Id).ToHashSet();
        foreach (var step in registered.Steps.Where(s => !matched.Contains(s.Id)))
        {
            if (MayDelete(PluginPart.Step, step.Step.Name, step.Id, step.Step.TypeName, step.IsManaged))
            {
                Delete(Phase.DeleteSteps, PluginPart.Step, step.Step.Name, step.Id, "sdkmessageprocessingsteps");
            }
        }

        var declared = _local.Types.Where(t => t.CustomApi is not null).Select(t => FullName(t.CustomApi!)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var api in registered.CustomApis.Where(a => !declared.Contains(a.Api.UniqueName)))
        {
            if (MayDelete(PluginPart.CustomApi, api.Api.UniqueName, api.Id, api.TypeName!, api.IsManaged))
            {
                Delete(Phase.DeleteApis, PluginPart.CustomApi, api.Api.UniqueName, api.Id, "customapis");
            }
        }

        foreach (var type in registered.Types.Where(t => !_local.ClassNames.Contains(t.Name)))
        {
            Delete(Phase.DeleteTypes, PluginPart.Type, type.Name, type.Id, "plugintypes");
        }
    }

    private bool MayDelete(PluginPart kind, string name, Guid id, string typeName, bool isManaged)
    {
        var classExists = _local.ClassNames.Contains(typeName);
        KeptReason? reason = classExists && _local.Types.All(t => t.Name != typeName) ? KeptReason.NoDeclarations
            : isManaged ? KeptReason.Managed
            : !_context.Components.Contains(id) ? KeptReason.OutsideSolution
            : _mode == PluginDeployMode.Add ? KeptReason.AddMode
            : null;
        if (reason is null)
        {
            return true;
        }

        if (!classExists)
        {
            var why = reason == KeptReason.Managed ? "belongs to a managed solution" : $"is not in solution '{_context.Solution.UniqueName}'";
            throw new SchemaConflictException(
                $"The assembly no longer contains class {typeName}, but '{name}' still uses it and {why}. "
                + "Remove it there first, or add it to the solution of the deployment.");
        }

        _kept.Add(new KeptRegistration(kind, name, id, reason.Value));
        return false;
    }

    private void WriteAssembly()
    {
        var values = new Dictionary<string, object?>
        {
            ["content"] = Convert.ToBase64String(_local.Content.Span),
            ["version"] = _local.Version,
            ["culture"] = _local.Culture,
            ["publickeytoken"] = _local.PublicKeyToken,
            // Daxif and XrmSync compare this value
            ["sourcehash"] = SourceHash(_local.Content.Span),
        };
        Guid assemblyId;
        if (_registered is null)
        {
            assemblyId = Guid.NewGuid();
            values["pluginassemblyid"] = assemblyId;
            values["name"] = _local.Name;
            values["sourcetype"] = 0; // stored in the database
            values["isolationmode"] = 2; // sandbox
            Create(Phase.Assembly, PluginPart.Assembly, _local.Name, assemblyId, "pluginassemblies", values);
        }
        else
        {
            assemblyId = _registered.Id;
            if (!_registered.Content.Span.SequenceEqual(_local.Content.Span))
            {
                List<string> changed = _registered.Version == _local.Version ? ["content"] : ["content", "version"];
                Add(Phase.Assembly, new(PluginAction.Update, PluginPart.Assembly, _local.Name, assemblyId, changed), HttpMethod.Patch, $"pluginassemblies({assemblyId})", values);
            }

            if (!_context.Components.Contains(assemblyId))
            {
                // Dataverse answers a PATCH of an assembly with the solution header with an unexpected error
                var parameters = new Dictionary<string, object?>
                {
                    ["ComponentId"] = assemblyId,
                    ["ComponentType"] = AssemblyComponent,
                    ["SolutionUniqueName"] = _context.Solution.UniqueName,
                    ["AddRequiredComponents"] = false,
                };
                Add(Phase.Assembly, new(PluginAction.AddToSolution, PluginPart.Assembly, _local.Name, assemblyId, []), HttpMethod.Post, "AddSolutionComponent", parameters);
            }
        }

        foreach (var type in _local.Types.Where(t => (t.Steps.Count > 0 || t.CustomApi is not null) && !_typeIds.ContainsKey(t.Name)))
        {
            var id = Guid.NewGuid();
            _typeIds[type.Name] = id;
            Create(Phase.Types, PluginPart.Type, type.Name, id, "plugintypes", new()
            {
                ["plugintypeid"] = id,
                ["typename"] = type.Name,
                ["name"] = type.Name,
                ["friendlyname"] = id.ToString(),
                ["pluginassemblyid@odata.bind"] = $"/pluginassemblies({assemblyId})",
            });
        }
    }

    private void WriteSteps()
    {
        foreach (var (step, registered) in Match(_local, _registered))
        {
            if (registered is not null)
            {
                UpdateStep(step, registered);
            }
            else if (_mode != PluginDeployMode.Delete)
            {
                CreateStep(step);
            }
        }
    }

    private void CreateStep(PluginStep step)
    {
        var id = Guid.NewGuid();
        var (message, filter) = _context.Messages[StepKey.Of(step)];
        var values = new Dictionary<string, object?>
        {
            ["sdkmessageprocessingstepid"] = id,
            ["stage"] = step.Stage,
            ["mode"] = step.IsAsync ? 1 : 0,
            ["plugintypeid@odata.bind"] = $"/plugintypes({_typeIds[step.TypeName]})",
            ["sdkmessageid@odata.bind"] = $"/sdkmessages({message})",
        };
        if (filter is { } table)
        {
            values["sdkmessagefilterid@odata.bind"] = $"/sdkmessagefilters({table})";
        }

        foreach (var (_, column, value) in StepValues(step).Where(v => v.Value is not null))
        {
            values[column] = value;
        }

        Create(Phase.Steps, PluginPart.Step, step.Name, id, "sdkmessageprocessingsteps", values);
        foreach (var image in step.Images)
        {
            CreateImage(step, id, image);
        }
    }

    private void UpdateStep(PluginStep step, RegisteredStep registered)
    {
        var old = registered.Step;
        List<string> changed = [];
        Compare(changed, "name", step.Name == old.Name);
        Compare(changed, "rank", step.Rank == old.Rank);
        Compare(changed, "deployment", step.Deployment == old.Deployment);
        Compare(changed, "filterColumns", SameColumns(step.FilterColumns, old.FilterColumns));
        Compare(changed, "runAsUser", step.RunAsUser == old.RunAsUser);
        Compare(changed, "deleteJobOnSuccess", step.DeleteJobOnSuccess == old.DeleteJobOnSuccess);

        var images = registered.Images.ToDictionary(i => i.Image.Name, StringComparer.OrdinalIgnoreCase);
        if (registered.IsManaged)
        {
            if (changed.Count > 0 || images.Count != step.Images.Count || step.Images.Any(i => !images.TryGetValue(i.Name, out var o) || ImageChanges(i, o.Image).Count > 0))
            {
                _kept.Add(new KeptRegistration(PluginPart.Step, old.Name, registered.Id, KeptReason.Managed));
            }

            return;
        }

        if (_mode != PluginDeployMode.Delete)
        {
            var values = StepValues(step).Where(v => changed.Contains(v.Property)).ToDictionary(v => v.Column, v => v.Value);
            Update(Phase.Steps, PluginPart.Step, step.Name, registered.Id, "sdkmessageprocessingsteps", changed, values, ("name", step.Name));
        }

        foreach (var image in step.Images)
        {
            if (images.Remove(image.Name, out var existing))
            {
                if (_mode != PluginDeployMode.Delete && ImageChanges(image, existing.Image) is { Count: > 0 } imageChanges)
                {
                    Add(
                        Phase.Images,
                        new(PluginAction.Update, PluginPart.Image, $"{step.Name}, {image.Name}", existing.Id, imageChanges),
                        HttpMethod.Patch,
                        $"sdkmessageprocessingstepimages({existing.Id})",
                        ImageValues(image, registered.Id));
                }
            }
            else if (_mode != PluginDeployMode.Delete)
            {
                CreateImage(step, registered.Id, image);
            }
        }

        foreach (var image in images.Values)
        {
            RemovePart(PluginPart.Image, $"{step.Name}, {image.Image.Name}", image.Id, Phase.DeleteSteps, "sdkmessageprocessingstepimages");
        }
    }

    private void CreateImage(PluginStep step, Guid stepId, PluginImage image)
    {
        var id = Guid.NewGuid();
        var values = ImageValues(image, stepId);
        values["sdkmessageprocessingstepimageid"] = id;
        values["messagepropertyname"] = PluginRules.ImageProperty(step.Message);
        Create(Phase.Images, PluginPart.Image, $"{step.Name}, {image.Name}", id, "sdkmessageprocessingstepimages", values);
    }

    private void WriteCustomApis()
    {
        var existing = (_registered?.CustomApis ?? _context.CustomApis).ToDictionary(a => a.Api.UniqueName, StringComparer.OrdinalIgnoreCase);
        foreach (var type in _local.Types.Where(t => t.CustomApi is not null))
        {
            var api = type.CustomApi! with { UniqueName = FullName(type.CustomApi!) };
            if (existing.TryGetValue(api.UniqueName, out var registered))
            {
                UpdateCustomApi(type.Name, api, registered);
            }
            else if (_mode != PluginDeployMode.Delete)
            {
                CreateCustomApi(type.Name, api, new(PluginAction.Create, PluginPart.CustomApi, api.UniqueName, Guid.NewGuid(), []));
            }
        }
    }

    private void CreateCustomApi(string typeName, CustomApi api, PluginChange change)
    {
        var values = new Dictionary<string, object?>
        {
            ["customapiid"] = change.Id,
            ["uniquename"] = api.UniqueName,
            ["isfunction"] = api.IsFunction,
            ["workflowsdkstepenabled"] = api.EnabledForWorkflow,
            ["allowedcustomprocessingsteptype"] = api.AllowedStepType,
            ["bindingtype"] = api.BindingType,
        };
        if (api.BoundTable is not null)
        {
            values["boundentitylogicalname"] = api.BoundTable;
        }

        if (api.Owner is { } owner)
        {
            values["ownerid@odata.bind"] = $"/systemusers({owner})";
        }

        foreach (var (_, column, value) in ApiValues(api, typeName).Where(v => v.Value is not null))
        {
            values[column] = value;
        }

        Add(Phase.Apis, change, HttpMethod.Post, "customapis", values, inSolution: true);
        foreach (var kind in ParameterKind.All)
        {
            foreach (var parameter in kind.Declared(api))
            {
                CreateParameter(kind, api, change.Id, parameter, new(PluginAction.Create, kind.Part, $"{api.UniqueName}, {parameter.UniqueName}", Guid.NewGuid(), []));
            }
        }
    }

    private void UpdateCustomApi(string typeName, CustomApi api, RegisteredCustomApi registered)
    {
        var old = registered.Api;
        if (registered.TypeId is { } typeId && _registered?.Types.Any(t => t.Id == typeId) != true)
        {
            throw new SchemaConflictException($"Custom API '{api.UniqueName}' is implemented by {registered.TypeName} of another assembly.");
        }

        List<string> fixedChanges = [];
        Compare(fixedChanges, "isFunction", api.IsFunction == old.IsFunction);
        Compare(fixedChanges, "enabledForWorkflow", api.EnabledForWorkflow == old.EnabledForWorkflow);
        Compare(fixedChanges, "allowedStepType", api.AllowedStepType == old.AllowedStepType);
        Compare(fixedChanges, "bindingType", api.BindingType == old.BindingType);
        Compare(fixedChanges, "boundTable", string.Equals(api.BoundTable, old.BoundTable, StringComparison.OrdinalIgnoreCase));

        List<string> changed = [];
        Compare(changed, "type", typeName == registered.TypeName);
        Compare(changed, "name", api.Name == old.Name);
        Compare(changed, "displayName", api.DisplayName == old.DisplayName);
        Compare(changed, "description", api.Description is null || api.Description == old.Description);
        Compare(changed, "isPrivate", api.IsPrivate == old.IsPrivate);
        Compare(changed, "isCustomizable", api.IsCustomizable == old.IsCustomizable);
        Compare(changed, "executePrivilege", api.ExecutePrivilege == old.ExecutePrivilege);

        if (registered.IsManaged)
        {
            if (fixedChanges.Count + changed.Count > 0)
            {
                _kept.Add(new KeptRegistration(PluginPart.CustomApi, api.UniqueName, registered.Id, KeptReason.Managed));
            }

            return;
        }

        // its old class must go before the new assembly arrives, and with it everything that uses the class
        var losesClass = registered.TypeName is { } oldType && !_local.ClassNames.Contains(oldType);
        if (fixedChanges.Count > 0 || losesClass)
        {
            if (_mode == PluginDeployMode.Delete)
            {
                if (losesClass)
                {
                    Delete(Phase.DeleteApis, PluginPart.CustomApi, api.UniqueName, registered.Id, "customapis");
                }

                return;
            }

            Add(Phase.DeleteApis, null, HttpMethod.Delete, $"customapis({registered.Id})", null, $"delete custom API '{api.UniqueName}' to create it again");
            CreateCustomApi(typeName, api, new(PluginAction.Recreate, PluginPart.CustomApi, api.UniqueName, Guid.NewGuid(), [.. fixedChanges, .. changed]));
            return;
        }

        if (_mode != PluginDeployMode.Delete)
        {
            var values = ApiValues(api, typeName).Where(v => changed.Contains(v.Property)).ToDictionary(v => v.Column, v => v.Value);
            Update(Phase.Apis, PluginPart.CustomApi, api.UniqueName, registered.Id, "customapis", changed, values, ("name", api.Name));
        }

        foreach (var kind in ParameterKind.All)
        {
            UpdateParameters(kind, api, registered);
        }
    }

    private void UpdateParameters(ParameterKind kind, CustomApi api, RegisteredCustomApi registered)
    {
        var existing = kind.Registered(registered).ToDictionary(p => p.Parameter.UniqueName, StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in kind.Declared(api))
        {
            var name = $"{api.UniqueName}, {parameter.UniqueName}";
            var found = existing.Remove(parameter.UniqueName, out var match);
            if (_mode == PluginDeployMode.Delete)
            {
                continue;
            }

            if (!found)
            {
                CreateParameter(kind, api, registered.Id, parameter, new(PluginAction.Create, kind.Part, name, Guid.NewGuid(), []));
                continue;
            }

            var old = match!.Parameter;
            List<string> fixedChanges = [];
            Compare(fixedChanges, "type", parameter.Type == old.Type);
            Compare(fixedChanges, "isOptional", parameter.IsOptional == old.IsOptional);
            Compare(fixedChanges, "table", string.Equals(parameter.Table, old.Table, StringComparison.OrdinalIgnoreCase));

            List<string> changed = [];
            Compare(changed, "name", parameter.Name == old.Name);
            Compare(changed, "displayName", parameter.DisplayName == old.DisplayName);
            Compare(changed, "description", parameter.Description is null || parameter.Description == old.Description);
            Compare(changed, "isCustomizable", parameter.IsCustomizable == old.IsCustomizable);

            if (fixedChanges.Count > 0)
            {
                Add(Phase.DeleteApis, null, HttpMethod.Delete, $"{kind.EntitySet}({match.Id})", null, $"delete '{name}' to create it again");
                CreateParameter(kind, api, registered.Id, parameter, new(PluginAction.Recreate, kind.Part, name, Guid.NewGuid(), [.. fixedChanges, .. changed]));
            }
            else
            {
                var values = ParameterValues(parameter).Where(v => changed.Contains(v.Property)).ToDictionary(v => v.Column, v => v.Value);
                Update(Phase.Parameters, kind.Part, name, match.Id, kind.EntitySet, changed, values, ("name", parameter.Name));
            }
        }

        foreach (var obsolete in existing.Values)
        {
            RemovePart(kind.Part, $"{api.UniqueName}, {obsolete.Parameter.UniqueName}", obsolete.Id, Phase.DeleteApis, kind.EntitySet);
        }
    }

    private void CreateParameter(ParameterKind kind, CustomApi api, Guid apiId, CustomApiParameter parameter, PluginChange change)
    {
        var values = ParameterValues(parameter).ToDictionary(v => v.Column, v => v.Value);
        values[kind.IdColumn] = change.Id;
        values["uniquename"] = parameter.UniqueName;
        values["description"] = parameter.Description ?? parameter.DisplayName;
        values["type"] = parameter.Type;
        values["CustomAPIId@odata.bind"] = $"/customapis({apiId})";
        if (parameter.Table is not null)
        {
            values["logicalentityname"] = parameter.Table;
        }

        if (kind.Part == PluginPart.RequestParameter)
        {
            values["isoptional"] = parameter.IsOptional;
        }

        Add(Phase.Parameters, change, HttpMethod.Post, kind.EntitySet, values, inSolution: true);
    }

    private void RemovePart(PluginPart kind, string name, Guid id, Phase phase, string entitySet)
    {
        if (_mode == PluginDeployMode.Add)
        {
            _kept.Add(new KeptRegistration(kind, name, id, KeptReason.AddMode));
        }
        else
        {
            Delete(phase, kind, name, id, entitySet);
        }
    }

    private void Create(Phase phase, PluginPart kind, string name, Guid id, string entitySet, Dictionary<string, object?> values) =>
        // classes and images are no solution components of their own
        Add(phase, new(PluginAction.Create, kind, name, id, []), HttpMethod.Post, entitySet, values, inSolution: kind is not (PluginPart.Type or PluginPart.Image));

    private void Delete(Phase phase, PluginPart kind, string name, Guid id, string entitySet) =>
        Add(phase, new(PluginAction.Delete, kind, name, id, []), HttpMethod.Delete, $"{entitySet}({id})", null);

    // A PATCH with the solution header adds the record to the solution, even when no value changes.
    private void Update(
        Phase phase,
        PluginPart kind,
        string name,
        Guid id,
        string entitySet,
        List<string> changed,
        Dictionary<string, object?> values,
        (string Column, object Value) unchanged)
    {
        var path = $"{entitySet}({id})";
        if (!_context.Components.Contains(id))
        {
            Add(phase, new(PluginAction.AddToSolution, kind, name, id, []), HttpMethod.Patch, path, new() { [unchanged.Column] = unchanged.Value }, inSolution: true);
        }

        if (changed.Count > 0)
        {
            Add(phase, new(PluginAction.Update, kind, name, id, changed), HttpMethod.Patch, path, values);
        }
    }

    private void Add(Phase phase, PluginChange change, HttpMethod method, string path, Dictionary<string, object?>? body, bool inSolution = false) =>
        Add(phase, change, method, path, body, Describe(change), inSolution);

    private void Add(
        Phase phase, PluginChange? change, HttpMethod method, string path, Dictionary<string, object?>? body, string description, bool inSolution = false) =>
        _steps.Add((phase, change, new ChangeSetOperation(method, path, body, description) { Solution = inSolution ? _context.Solution.UniqueName : null }));

    private static string Describe(PluginChange change)
    {
        var kind = change.Kind switch
        {
            PluginPart.Assembly => "assembly",
            PluginPart.Type => "plugin type",
            PluginPart.Step => "step",
            PluginPart.Image => "image",
            PluginPart.CustomApi => "custom API",
            PluginPart.RequestParameter => "request parameter",
            _ => "response property",
        };
        return change.Action switch
        {
            PluginAction.Create or PluginAction.Recreate => $"create {kind} '{change.Name}'",
            PluginAction.Update => $"update {kind} '{change.Name}'",
            PluginAction.Delete => $"delete {kind} '{change.Name}'",
            _ => $"add {kind} '{change.Name}' to the solution",
        };
    }

    private string FullName(CustomApi api) => $"{_context.Solution.Publisher.Prefix}_{api.UniqueName}";

    private static void Compare(List<string> changed, string property, bool same)
    {
        if (!same)
        {
            changed.Add(property);
        }
    }

    private static bool SameColumns(IReadOnlyList<string> left, IReadOnlyList<string> right) =>
        left.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(right);

    private static List<string> ImageChanges(PluginImage image, PluginImage old)
    {
        List<string> changed = [];
        Compare(changed, "alias", image.Alias == old.Alias);
        Compare(changed, "kind", image.Kind == old.Kind);
        Compare(changed, "columns", SameColumns(image.Columns, old.Columns));
        return changed;
    }

    private static List<(string Property, string Column, object? Value)> StepValues(PluginStep step) =>
    [
        ("name", "name", step.Name),
        ("rank", "rank", step.Rank),
        ("deployment", "supporteddeployment", step.Deployment),
        ("filterColumns", "filteringattributes", step.FilterColumns.Count == 0 ? null : string.Join(',', step.FilterColumns)),
        ("runAsUser", "impersonatinguserid@odata.bind", step.RunAsUser is { } user ? $"/systemusers({user})" : null),
        ("deleteJobOnSuccess", "asyncautodelete", step.DeleteJobOnSuccess),
    ];

    // Dataverse answers an update without the step with an unexpected error
    private static Dictionary<string, object?> ImageValues(PluginImage image, Guid stepId) => new()
    {
        ["sdkmessageprocessingstepid@odata.bind"] = $"/sdkmessageprocessingsteps({stepId})",
        ["name"] = image.Name,
        ["entityalias"] = image.Alias,
        ["imagetype"] = image.Kind,
        ["attributes"] = image.Columns.Count == 0 ? null : string.Join(',', image.Columns),
    };

    private List<(string Property, string Column, object? Value)> ApiValues(CustomApi api, string typeName) =>
    [
        ("type", "PluginTypeId@odata.bind", $"/plugintypes({_typeIds.GetValueOrDefault(typeName)})"),
        ("name", "name", api.Name),
        ("displayName", "displayname", api.DisplayName),
        ("description", "description", api.Description ?? api.DisplayName),
        ("isPrivate", "isprivate", api.IsPrivate),
        ("isCustomizable", "iscustomizable", ManagedProperty(api.IsCustomizable)),
        ("executePrivilege", "executeprivilegename", api.ExecutePrivilege),
    ];

    private static List<(string Property, string Column, object? Value)> ParameterValues(CustomApiParameter parameter) =>
    [
        ("name", "name", parameter.Name),
        ("displayName", "displayname", parameter.DisplayName),
        ("description", "description", parameter.Description),
        ("isCustomizable", "iscustomizable", ManagedProperty(parameter.IsCustomizable)),
    ];

    private static Dictionary<string, object?> ManagedProperty(bool value) => new() { ["Value"] = value };

#pragma warning disable CA5350 // a checksum other tools expect, not a protection
    private static string SourceHash(ReadOnlySpan<byte> content) => Convert.ToHexString(SHA1.HashData(content));
#pragma warning restore CA5350

    private sealed record ParameterKind(
        PluginPart Part,
        string EntitySet,
        string IdColumn,
        Func<CustomApi, IReadOnlyList<CustomApiParameter>> Declared,
        Func<RegisteredCustomApi, IReadOnlyList<RegisteredParameter>> Registered)
    {
        internal static readonly ParameterKind[] All =
        [
            new(PluginPart.RequestParameter, "customapirequestparameters", "customapirequestparameterid", a => a.RequestParameters, a => a.RequestParameters),
            new(PluginPart.ResponseProperty, "customapiresponseproperties", "customapiresponsepropertyid", a => a.ResponseProperties, a => a.ResponseProperties),
        ];
    }
}
