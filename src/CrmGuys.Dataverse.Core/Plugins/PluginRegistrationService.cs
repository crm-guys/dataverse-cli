using System.Text.Json.Serialization;
using CrmGuys.Dataverse.Core.WebApi;

namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>Reads the plugins registered in an environment.</summary>
public sealed class PluginRegistrationService
{
    // the stage in which Dataverse runs the implementation of a custom API
    private const int MainOperation = 30;

    private const string AssemblyColumns = "pluginassemblyid,name,version,ismanaged,_packageid_value";
    private const string ParameterColumns = "uniquename,name,displayname,description,type,logicalentityname,iscustomizable";

    private readonly DataverseClient _client;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public PluginRegistrationService(DataverseClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Lists the registered assemblies with their classes, steps and custom APIs.</summary>
    /// <param name="name">The name of the assembly, or <see langword="null"/> for every unmanaged one.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The assemblies by name.</returns>
    /// <exception cref="DataverseException">No assembly has that name, or a request failed.</exception>
    public async Task<IReadOnlyList<RegisteredAssembly>> ListAsync(string? name, CancellationToken cancellationToken)
    {
        var filter = name is null ? "ismanaged eq false" : $"name eq {ODataLiteral.String(name)}";
        var records = await _client.GetCollectionAsync<AssemblyRecord>(
            $"pluginassemblies?$select={AssemblyColumns}&$filter={filter}&$orderby=name", cancellationToken).ConfigureAwait(false);
        if (name is not null && records.Count == 0)
        {
            throw new DataverseException($"Plugin assembly '{name}' does not exist in {_client.Connection.Environment}.");
        }

        var assemblies = new List<RegisteredAssembly>();
        foreach (var record in records)
        {
            assemblies.Add(await ReadAsync(record, [], cancellationToken).ConfigureAwait(false));
        }

        return assemblies;
    }

    /// <summary>Finds the registration of an assembly to deploy, with its content.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="customApis">Unique names of custom APIs to read too, also when another assembly implements them.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>The registration, or <see langword="null"/> when the assembly is not registered.</returns>
    /// <exception cref="InputException">Several versions of the assembly are registered and none has its major and minor version.</exception>
    /// <exception cref="DataverseException">A request failed.</exception>
    internal async Task<RegisteredAssembly?> FindAsync(PluginAssembly assembly, IReadOnlyList<string> customApis, CancellationToken cancellationToken)
    {
        var records = await _client.GetCollectionAsync<AssemblyRecord>(
            $"pluginassemblies?$select={AssemblyColumns}&$filter=name eq {ODataLiteral.String(assembly.Name)}", cancellationToken).ConfigureAwait(false);
        if (records.Count == 0)
        {
            return null;
        }

        var record = records[0];
        if (records.Count > 1)
        {
            var version = Version.Parse(assembly.Version);
            record = records.FirstOrDefault(r => Version.TryParse(r.Version, out var v) && v.Major == version.Major && v.Minor == version.Minor)
                ?? throw new InputException(
                    $"Several versions of assembly '{assembly.Name}' are registered ({string.Join(", ", records.Select(r => r.Version))}), "
                    + $"and none matches {version.Major}.{version.Minor}. dv cannot tell which one to update.");
        }

        var content = await _client.GetAsync<AssemblyRecord>($"pluginassemblies({record.Id})?$select=content", cancellationToken).ConfigureAwait(false);
        var registered = await ReadAsync(record, customApis, cancellationToken).ConfigureAwait(false);
        return registered with { Content = Convert.FromBase64String(content.Content ?? string.Empty) };
    }

    /// <summary>Reads custom APIs by unique name.</summary>
    /// <param name="uniqueNames">The unique names.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The custom APIs that exist.</returns>
    /// <exception cref="DataverseException">The request failed.</exception>
    internal async Task<IReadOnlyList<RegisteredCustomApi>> FindCustomApisAsync(IReadOnlyList<string> uniqueNames, CancellationToken cancellationToken) =>
        uniqueNames.Count == 0 ? [] : await ReadCustomApisAsync(NamedApis(uniqueNames), cancellationToken).ConfigureAwait(false);

    private static string NamedApis(IReadOnlyList<string> uniqueNames) =>
        string.Join(" or ", uniqueNames.Select(n => $"uniquename eq {ODataLiteral.String(n)}"));

    private async Task<RegisteredAssembly> ReadAsync(AssemblyRecord record, IReadOnlyList<string> customApis, CancellationToken cancellationToken)
    {
        var types = await _client.GetCollectionAsync<TypeRecord>(
            $"plugintypes?$select=typename&$filter=_pluginassemblyid_value eq {record.Id}&$orderby=typename", cancellationToken).ConfigureAwait(false);
        var names = types.ToDictionary(t => t.Id, t => t.Name);

        var steps = await _client.GetCollectionAsync<StepRecord>(
            "sdkmessageprocessingsteps?$select=name,stage,mode,rank,supporteddeployment,filteringattributes,asyncautodelete,statecode,ismanaged,"
                + "_plugintypeid_value,_impersonatinguserid_value"
                + "&$expand=sdkmessageid($select=name),sdkmessagefilterid($select=primaryobjecttypecode),"
                + "sdkmessageprocessingstepid_sdkmessageprocessingstepimage($select=name,entityalias,imagetype,attributes)"
                + $"&$filter=plugintypeid/_pluginassemblyid_value eq {record.Id} and stage ne {MainOperation}&$orderby=name",
            cancellationToken).ConfigureAwait(false);

        var apiFilter = $"PluginTypeId/_pluginassemblyid_value eq {record.Id}";
        if (customApis.Count > 0)
        {
            apiFilter += $" or {NamedApis(customApis)}";
        }

        return new RegisteredAssembly(
            record.Id,
            record.Name,
            record.Version ?? string.Empty,
            record.IsManaged,
            [.. types.Select(t => new RegisteredType(t.Id, t.Name))],
            [.. steps.Where(s => s.TypeId is { } type && names.ContainsKey(type)).Select(s => s.ToStep(names[s.TypeId!.Value]))],
            await ReadCustomApisAsync(apiFilter, cancellationToken).ConfigureAwait(false))
        {
            IsInPackage = record.PackageId is not null,
        };
    }

    private async Task<IReadOnlyList<RegisteredCustomApi>> ReadCustomApisAsync(string filter, CancellationToken cancellationToken)
    {
        var records = await _client.GetCollectionAsync<ApiRecord>(
            "customapis?$select=uniquename,name,displayname,description,isfunction,workflowsdkstepenabled,allowedcustomprocessingsteptype,"
                + "bindingtype,boundentitylogicalname,iscustomizable,isprivate,executeprivilegename,ismanaged"
                + "&$expand=PluginTypeId($select=typename),"
                + $"CustomAPIRequestParameters($select={ParameterColumns},isoptional),CustomAPIResponseProperties($select={ParameterColumns})"
                + $"&$filter={filter}&$orderby=uniquename",
            cancellationToken).ConfigureAwait(false);
        return [.. records.Select(r => r.ToApi())];
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string[] Columns(string? list) =>
        list?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private sealed class AssemblyRecord
    {
        [JsonPropertyName("pluginassemblyid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        [JsonPropertyName("_packageid_value")]
        public Guid? PackageId { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }
    }

    private sealed class TypeRecord
    {
        [JsonPropertyName("plugintypeid")]
        public Guid Id { get; set; }

        [JsonPropertyName("typename")]
        public string Name { get; set; } = string.Empty;
    }

    private sealed class StepRecord
    {
        [JsonPropertyName("sdkmessageprocessingstepid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("stage")]
        public int Stage { get; set; }

        [JsonPropertyName("mode")]
        public int Mode { get; set; }

        [JsonPropertyName("rank")]
        public int? Rank { get; set; }

        [JsonPropertyName("supporteddeployment")]
        public int? Deployment { get; set; }

        [JsonPropertyName("filteringattributes")]
        public string? FilterColumns { get; set; }

        [JsonPropertyName("asyncautodelete")]
        public bool? DeleteJobOnSuccess { get; set; }

        [JsonPropertyName("statecode")]
        public int State { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        [JsonPropertyName("_plugintypeid_value")]
        public Guid? TypeId { get; set; }

        [JsonPropertyName("_impersonatinguserid_value")]
        public Guid? RunAsUser { get; set; }

        [JsonPropertyName("sdkmessageid")]
        public MessageRecord? Message { get; set; }

        [JsonPropertyName("sdkmessagefilterid")]
        public FilterRecord? Filter { get; set; }

        [JsonPropertyName("sdkmessageprocessingstepid_sdkmessageprocessingstepimage")]
        public List<ImageRecord> Images { get; set; } = [];

        internal RegisteredStep ToStep(string typeName)
        {
            // "none" stands for every table
            var table = NullIfEmpty(Filter?.Table) is { } name && name != "none" ? name : null;
            return new(
                Id,
                IsManaged,
                State == 0,
                new PluginStep
                {
                    TypeName = typeName,
                    Message = Message?.Name ?? string.Empty,
                    Table = table,
                    Stage = Stage,
                    IsAsync = Mode == 1,
                    Name = Name ?? string.Empty,
                    Rank = Rank ?? 0,
                    Deployment = Deployment ?? 0,
                    FilterColumns = Columns(FilterColumns),
                    RunAsUser = RunAsUser,
                    DeleteJobOnSuccess = DeleteJobOnSuccess ?? false,
                    Images = [.. Images.Select(i => i.ToImage().Image)],
                },
                [.. Images.Select(i => i.ToImage())]);
        }
    }

    private sealed class MessageRecord
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    private sealed class FilterRecord
    {
        [JsonPropertyName("primaryobjecttypecode")]
        public string? Table { get; set; }
    }

    private sealed class ImageRecord
    {
        [JsonPropertyName("sdkmessageprocessingstepimageid")]
        public Guid Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("entityalias")]
        public string? Alias { get; set; }

        [JsonPropertyName("imagetype")]
        public int Kind { get; set; }

        [JsonPropertyName("attributes")]
        public string? Attributes { get; set; }

        internal RegisteredImage ToImage() => new(Id, new PluginImage(Name ?? string.Empty, Alias ?? string.Empty, Kind, Columns(Attributes)));
    }

    private sealed class ManagedProperty
    {
        [JsonPropertyName("Value")]
        public bool Value { get; set; }
    }

    private sealed class ApiRecord
    {
        [JsonPropertyName("customapiid")]
        public Guid Id { get; set; }

        [JsonPropertyName("uniquename")]
        public string UniqueName { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("displayname")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("isfunction")]
        public bool IsFunction { get; set; }

        [JsonPropertyName("workflowsdkstepenabled")]
        public bool EnabledForWorkflow { get; set; }

        [JsonPropertyName("allowedcustomprocessingsteptype")]
        public int AllowedStepType { get; set; }

        [JsonPropertyName("bindingtype")]
        public int BindingType { get; set; }

        [JsonPropertyName("boundentitylogicalname")]
        public string? BoundTable { get; set; }

        [JsonPropertyName("iscustomizable")]
        public ManagedProperty? IsCustomizable { get; set; }

        [JsonPropertyName("isprivate")]
        public bool IsPrivate { get; set; }

        [JsonPropertyName("executeprivilegename")]
        public string? ExecutePrivilege { get; set; }

        [JsonPropertyName("ismanaged")]
        public bool IsManaged { get; set; }

        [JsonPropertyName("PluginTypeId")]
        public TypeRecord? Type { get; set; }

        [JsonPropertyName("CustomAPIRequestParameters")]
        public List<RequestParameterRecord> RequestParameters { get; set; } = [];

        [JsonPropertyName("CustomAPIResponseProperties")]
        public List<ResponsePropertyRecord> ResponseProperties { get; set; } = [];

        internal RegisteredCustomApi ToApi()
        {
            List<RegisteredParameter> request = [.. RequestParameters.Select(p => new RegisteredParameter(p.Id, p.ToParameter(p.IsOptional)))];
            List<RegisteredParameter> response = [.. ResponseProperties.Select(p => new RegisteredParameter(p.Id, p.ToParameter(isOptional: false)))];
            return new(
                Id,
                IsManaged,
                Type?.Id,
                Type?.Name,
                new CustomApi
                {
                    UniqueName = UniqueName,
                    Name = Name ?? string.Empty,
                    DisplayName = DisplayName ?? string.Empty,
                    Description = NullIfEmpty(Description),
                    IsFunction = IsFunction,
                    EnabledForWorkflow = EnabledForWorkflow,
                    AllowedStepType = AllowedStepType,
                    BindingType = BindingType,
                    BoundTable = NullIfEmpty(BoundTable),
                    IsCustomizable = IsCustomizable?.Value ?? false,
                    IsPrivate = IsPrivate,
                    ExecutePrivilege = NullIfEmpty(ExecutePrivilege),
                    RequestParameters = [.. request.Select(p => p.Parameter)],
                    ResponseProperties = [.. response.Select(p => p.Parameter)],
                },
                request,
                response);
        }
    }

    private abstract class ParameterRecord
    {
        [JsonPropertyName("uniquename")]
        public string UniqueName { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("displayname")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("type")]
        public int Type { get; set; }

        [JsonPropertyName("logicalentityname")]
        public string? Table { get; set; }

        [JsonPropertyName("iscustomizable")]
        public ManagedProperty? IsCustomizable { get; set; }

        internal CustomApiParameter ToParameter(bool isOptional) => new(
            UniqueName,
            Name ?? string.Empty,
            DisplayName ?? string.Empty,
            NullIfEmpty(Description),
            Type,
            NullIfEmpty(Table),
            isOptional,
            IsCustomizable?.Value ?? false);
    }

    private sealed class RequestParameterRecord : ParameterRecord
    {
        [JsonPropertyName("customapirequestparameterid")]
        public Guid Id { get; set; }

        [JsonPropertyName("isoptional")]
        public bool IsOptional { get; set; }
    }

    private sealed class ResponsePropertyRecord : ParameterRecord
    {
        [JsonPropertyName("customapiresponsepropertyid")]
        public Guid Id { get; set; }
    }
}
