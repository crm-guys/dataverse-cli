namespace CrmGuys.Dataverse.Core.Plugins;

/// <summary>A plugin assembly file with the registrations its classes declare.</summary>
/// <param name="Name">The assembly name.</param>
/// <param name="Version">The assembly version.</param>
/// <param name="Culture">The culture, <c>neutral</c> for none.</param>
/// <param name="PublicKeyToken">The public key token in lower-case hex, or <see langword="null"/> when the assembly is not signed.</param>
/// <param name="Content">The bytes of the file.</param>
/// <param name="ClassNames">The full names of all classes in the assembly.</param>
/// <param name="Types">The classes that declare registrations in a way dv can read, also those that declare none.</param>
public sealed record PluginAssembly(
    string Name,
    string Version,
    string Culture,
    string? PublicKeyToken,
    ReadOnlyMemory<byte> Content,
    IReadOnlySet<string> ClassNames,
    IReadOnlyList<PluginType> Types);

/// <summary>A plugin class and what it declares.</summary>
/// <param name="Name">The full name of the class.</param>
/// <param name="Steps">The steps.</param>
/// <param name="CustomApi">The custom API the class implements, if any.</param>
public sealed record PluginType(string Name, IReadOnlyList<PluginStep> Steps, CustomApi? CustomApi);

/// <summary>A step: when Dataverse runs a plugin class.</summary>
public sealed record PluginStep
{
    /// <summary>The stage before the main operation, outside the transaction.</summary>
    public const int PreValidation = 10;

    /// <summary>The stage before the main operation.</summary>
    public const int PreOperation = 20;

    /// <summary>The stage after the main operation.</summary>
    public const int PostOperation = 40;

    /// <summary>Gets the full name of the plugin class.</summary>
    public required string TypeName { get; init; }

    /// <summary>Gets the message, such as <c>Update</c>.</summary>
    public required string Message { get; init; }

    /// <summary>Gets the logical name of the table, or <see langword="null"/> for every table.</summary>
    public string? Table { get; init; }

    /// <summary>Gets the stage, such as <see cref="PostOperation"/>.</summary>
    public required int Stage { get; init; }

    /// <summary>Gets a value indicating whether the step runs as a system job.</summary>
    public bool IsAsync { get; init; }

    /// <summary>Gets the name of the step.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the position among the steps of the same stage.</summary>
    public int Rank { get; init; } = 1;

    /// <summary>Gets where the step runs: 0 on the server, 1 in the Outlook client, 2 on both.</summary>
    public int Deployment { get; init; }

    /// <summary>Gets the columns whose change triggers the step; empty for any column.</summary>
    public IReadOnlyList<string> FilterColumns { get; init; } = [];

    /// <summary>Gets the user the step runs as, or <see langword="null"/> for the calling user.</summary>
    public Guid? RunAsUser { get; init; }

    /// <summary>Gets a value indicating whether the system job of an asynchronous step is deleted after it succeeded.</summary>
    public bool DeleteJobOnSuccess { get; init; }

    /// <summary>Gets the images.</summary>
    public IReadOnlyList<PluginImage> Images { get; init; } = [];

    /// <summary>Creates the name a step gets, the same as Daxif gives it.</summary>
    /// <param name="typeName">The full name of the plugin class.</param>
    /// <param name="isAsync">Whether the step runs as a system job.</param>
    /// <param name="stage">The stage.</param>
    /// <param name="message">The message.</param>
    /// <param name="table">The logical name of the table, or <see langword="null"/> for every table.</param>
    /// <returns>The name.</returns>
    internal static string CreateName(string typeName, bool isAsync, int stage, string message, string? table)
    {
        var stageName = stage switch
        {
            PreValidation => "PreValidation",
            PreOperation => "Pre",
            PostOperation => "Post",
            _ => "Unknown",
        };
        return $"{typeName}: {(isAsync ? "Asynchronous" : "Synchronous")} {stageName} {message} of {table ?? "any Entity"}";
    }
}

/// <summary>An image of a step: the values of the record before or after the operation.</summary>
/// <param name="Name">The name, unique within the step.</param>
/// <param name="Alias">The key the plugin reads the image with.</param>
/// <param name="Kind">0 for an image before the operation, 1 for one after it, 2 for both.</param>
/// <param name="Columns">The columns; empty for all.</param>
public sealed record PluginImage(string Name, string Alias, int Kind, IReadOnlyList<string> Columns);

/// <summary>A custom API. The unique name has no publisher prefix yet when it comes from an assembly.</summary>
public sealed record CustomApi
{
    /// <summary>Gets the unique name.</summary>
    public required string UniqueName { get; init; }

    /// <summary>Gets the name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the description, or <see langword="null"/> when none is declared.</summary>
    public string? Description { get; init; }

    /// <summary>Gets a value indicating whether the API is a function, called with GET.</summary>
    public bool IsFunction { get; init; }

    /// <summary>Gets a value indicating whether workflows can call the API.</summary>
    public bool EnabledForWorkflow { get; init; }

    /// <summary>Gets which steps others may register: 0 none, 1 asynchronous, 2 any.</summary>
    public int AllowedStepType { get; init; }

    /// <summary>Gets what the API is bound to: 0 nothing, 1 a record, 2 a collection of records.</summary>
    public int BindingType { get; init; }

    /// <summary>Gets the logical name of the table a bound API belongs to.</summary>
    public string? BoundTable { get; init; }

    /// <summary>Gets a value indicating whether the API can be customized.</summary>
    public bool IsCustomizable { get; init; }

    /// <summary>Gets a value indicating whether the API is hidden from the metadata.</summary>
    public bool IsPrivate { get; init; }

    /// <summary>Gets the privilege a caller needs, if any.</summary>
    public string? ExecutePrivilege { get; init; }

    /// <summary>Gets the user who owns the API, or <see langword="null"/> for the deploying user.</summary>
    public Guid? Owner { get; init; }

    /// <summary>Gets the request parameters.</summary>
    public IReadOnlyList<CustomApiParameter> RequestParameters { get; init; } = [];

    /// <summary>Gets the response properties.</summary>
    public IReadOnlyList<CustomApiParameter> ResponseProperties { get; init; } = [];
}

/// <summary>A request parameter or response property of a custom API.</summary>
/// <param name="UniqueName">The unique name.</param>
/// <param name="Name">The name.</param>
/// <param name="DisplayName">The display name.</param>
/// <param name="Description">The description, or <see langword="null"/> when none is declared.</param>
/// <param name="Type">The data type as numbered in Dataverse's <c>customapifieldtype</c>.</param>
/// <param name="Table">The logical name of the table of a record or reference, if any.</param>
/// <param name="IsOptional">Whether a request may leave the parameter out; always <see langword="false"/> for a response property.</param>
/// <param name="IsCustomizable">Whether it can be customized.</param>
public sealed record CustomApiParameter(
    string UniqueName,
    string Name,
    string DisplayName,
    string? Description,
    int Type,
    string? Table,
    bool IsOptional,
    bool IsCustomizable);
