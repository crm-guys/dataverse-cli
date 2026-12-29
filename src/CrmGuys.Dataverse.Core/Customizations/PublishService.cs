using System.Globalization;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using CrmGuys.Dataverse.Core.Apps;
using CrmGuys.Dataverse.Core.Choices;
using CrmGuys.Dataverse.Core.Tables;
using CrmGuys.Dataverse.Core.WebApi;
using CrmGuys.Dataverse.Core.WebResources;

namespace CrmGuys.Dataverse.Core.Customizations;

/// <summary>
/// Publishes customizations, so that apps show them and solution exports contain them. Dataverse
/// runs one customization at a time; while another one runs, such as a solution import or a
/// publish started by someone else, publishing waits and tries again. Publishing everything runs
/// as a system job, because it can take longer than a request stays open.
/// </summary>
public sealed class PublishService
{
    /// <summary>Gets how long publishing waits before it tries again while another customization runs.</summary>
    public static readonly TimeSpan LockRetryDelay = TimeSpan.FromSeconds(10);

    /// <summary>Gets how long publishing keeps trying while other customizations run.</summary>
    public static readonly TimeSpan LockWaitLimit = TimeSpan.FromMinutes(10);

    /// <summary>Gets how often the system job that publishes everything is checked.</summary>
    public static readonly TimeSpan JobPollInterval = TimeSpan.FromSeconds(5);

    /// <summary>Gets how long publishing everything is waited for.</summary>
    public static readonly TimeSpan JobWaitLimit = TimeSpan.FromMinutes(60);

    // CustomizationLockEx errors, EntityCustomizationLockException and SolutionConcurrencyFailure,
    // which Dataverse sends with status 429 while another publish or import runs
    private static readonly HashSet<string> LockErrorCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "0x8004F061", "0x8004F062", "0x8004F063", "0x8004F064", "0x8004F067", "0x80090412", "0x80071151",
    };

    private const int JobCompleted = 3;
    private const int JobSucceeded = 30;

    private readonly DataverseClient _client;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The client of the environment.</param>
    public PublishService(DataverseClient client)
        : this(client, TimeProvider.System)
    {
    }

    /// <summary>Creates the service with its own clock.</summary>
    /// <param name="client">The client of the environment.</param>
    /// <param name="time">The clock the waits run on.</param>
    internal PublishService(DataverseClient client, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _time = time;
    }

    /// <summary>Gets the callback that is told, for people, what publishing waits for.</summary>
    public Action<string>? Notice { get; init; }

    /// <summary>
    /// Publishes tables, global choices, web resources and apps in one request. Publishing a table
    /// publishes all its unpublished changes: forms, views, columns and ribbon, also those of other
    /// people. The drafts of forms, views, charts and web resources that go live are read first.
    /// </summary>
    /// <param name="request">What to publish.</param>
    /// <param name="cancellationToken">Cancels the requests and the waits.</param>
    /// <returns>What was published, by the names Dataverse knows them by, with the drafts that went live.</returns>
    /// <exception cref="InputException">The request names nothing to publish.</exception>
    /// <exception cref="Schema.SchemaConflictException">A choice name belongs to a global option set that is not a choice.</exception>
    /// <exception cref="DataverseException">
    /// A table, choice, web resource or app does not exist, a request failed, or other customizations
    /// kept running for longer than <see cref="LockWaitLimit"/>.
    /// </exception>
    public async Task<PublishResult> PublishAsync(PublishRequest request, CancellationToken cancellationToken)
    {
        var (result, parameterXml) = await PrepareAsync(request, cancellationToken).ConfigureAwait(false);
        await PublishXmlAsync(parameterXml, cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Publishes web resources that are known to exist, without reading their drafts first.</summary>
    /// <param name="ids">The IDs of the web resources; at least one.</param>
    /// <param name="cancellationToken">Cancels the request and the waits.</param>
    /// <returns>A task that completes when the web resources are published.</returns>
    /// <exception cref="DataverseException">
    /// The request failed, or other customizations kept running for longer than <see cref="LockWaitLimit"/>.
    /// </exception>
    internal Task PublishWebResourcesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken) =>
        PublishXmlAsync(ParameterXml([], [], ids, []), cancellationToken);

    /// <summary>
    /// Checks what <see cref="PublishAsync"/> would publish and lists the drafts of forms, views,
    /// charts and web resources it would take live, without publishing anything.
    /// </summary>
    /// <param name="request">What to publish.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>What would be published, by the names Dataverse knows them by, with the drafts that would go live.</returns>
    /// <exception cref="InputException">The request names nothing to publish.</exception>
    /// <exception cref="Schema.SchemaConflictException">A choice name belongs to a global option set that is not a choice.</exception>
    /// <exception cref="DataverseException">A table, choice, web resource or app does not exist, or a request failed.</exception>
    public async Task<PublishResult> PreviewAsync(PublishRequest request, CancellationToken cancellationToken) =>
        (await PrepareAsync(request, cancellationToken).ConfigureAwait(false)).Result;

    /// <summary>Publishes all customizations of the environment in a system job and waits for it.</summary>
    /// <param name="cancellationToken">Cancels the requests and the waits; the system job keeps running.</param>
    /// <returns>The ID of the system job.</returns>
    /// <exception cref="DataverseException">
    /// A request failed, other customizations kept running for longer than <see cref="LockWaitLimit"/>,
    /// or the system job failed or did not finish within <see cref="JobWaitLimit"/>.
    /// </exception>
    public async Task<Guid> PublishAllAsync(CancellationToken cancellationToken)
    {
        StartedJob? job = null;
        await RetryWhileLockedAsync(
            async () => job = await _client.InvokeAsync<StartedJob>("PublishAllXmlAsync", new Dictionary<string, object?>(), longRunning: false, cancellationToken)
                .ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        var id = job!.AsyncOperationId;
        Notice?.Invoke($"Publishing all customizations in system job {id}; waiting for it to finish.");
        await WaitForJobAsync(id, cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>Builds the <c>ParameterXml</c> of <c>PublishXml</c>.</summary>
    /// <param name="tables">The logical names of the tables.</param>
    /// <param name="choices">The names of the global choices.</param>
    /// <param name="webResources">The IDs of the web resources.</param>
    /// <param name="apps">The IDs of the apps.</param>
    /// <returns>The XML, in the element order of the publish request schema.</returns>
    internal static string ParameterXml(IEnumerable<string> tables, IEnumerable<string> choices, IEnumerable<Guid> webResources, IEnumerable<Guid> apps)
    {
        var root = new XElement("importexportxml");
        AddList(root, "entities", "entity", tables);
        AddList(root, "optionsets", "optionset", choices);
        AddList(root, "webresources", "webresource", webResources.Select(id => id.ToString("B")));
        AddList(root, "appmodules", "appmodule", apps.Select(id => id.ToString("D")));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static void AddList(XElement root, string listName, string itemName, IEnumerable<string> items)
    {
        var list = new XElement(listName, items.Select(item => new XElement(itemName, item)));
        if (list.HasElements)
        {
            root.Add(list);
        }
    }

    private static IEnumerable<string> Distinct(IEnumerable<string> names) => names.Distinct(StringComparer.OrdinalIgnoreCase);

    private async Task<(PublishResult Result, string ParameterXml)> PrepareAsync(PublishRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Tables.Count + request.Choices.Count + request.WebResources.Count + request.Apps.Count == 0)
        {
            throw new InputException("Name at least one table, choice, web resource or app to publish.");
        }

        var tables = new List<string>();
        foreach (var name in Distinct(request.Tables))
        {
            tables.Add((await new TableService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false)).LogicalName);
        }

        var choices = new List<string>();
        foreach (var name in Distinct(request.Choices))
        {
            choices.Add((await new ChoiceService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false)).Name);
        }

        var webResources = new List<WebResource>();
        foreach (var name in Distinct(request.WebResources))
        {
            webResources.Add(await new WebResourceService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false));
        }

        var apps = new List<App>();
        foreach (var name in Distinct(request.Apps))
        {
            apps.Add(await new AppService(_client).GetAsync(name, cancellationToken).ConfigureAwait(false));
        }

        var drafts = new List<Draft>();
        var draftService = new DraftService(_client);
        foreach (var table in tables)
        {
            drafts.AddRange(await draftService.ListAsync(table, cancellationToken).ConfigureAwait(false));
        }

        foreach (var webResource in webResources)
        {
            if (await draftService.GetAsync("webresource", webResource.Id, cancellationToken).ConfigureAwait(false) is { } draft)
            {
                drafts.Add(draft);
            }
        }

        return (
            new PublishResult(tables, choices, [.. webResources.Select(w => w.Name)], [.. apps.Select(a => a.UniqueName)], drafts),
            ParameterXml(tables, choices, webResources.Select(w => w.Id), apps.Select(a => a.Id)));
    }

    private Task PublishXmlAsync(string parameterXml, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, object?> { ["ParameterXml"] = parameterXml };
        return RetryWhileLockedAsync(() => _client.InvokeAsync("PublishXml", parameters, longRunning: true, cancellationToken), cancellationToken);
    }

    private static bool IsCustomizationLock(DataverseException exception) =>
        exception.ErrorCode is { } code && LockErrorCodes.Contains(code);

    private async Task RetryWhileLockedAsync(Func<Task> call, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            try
            {
                await call().ConfigureAwait(false);
                return;
            }
            catch (DataverseException ex) when (IsCustomizationLock(ex) && _time.GetElapsedTime(started) + LockRetryDelay <= LockWaitLimit)
            {
                Notice?.Invoke(string.Create(CultureInfo.InvariantCulture, $"{ex.Message} Trying again in {LockRetryDelay.TotalSeconds:0} seconds."));
                await Task.Delay(LockRetryDelay, _time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task WaitForJobAsync(Guid id, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        while (true)
        {
            var job = await _client.GetAsync<JobRecord>($"asyncoperations({id})?$select=statecode,statuscode,message,friendlymessage", cancellationToken)
                .ConfigureAwait(false);
            if (job.StateCode == JobCompleted)
            {
                if (job.StatusCode == JobSucceeded)
                {
                    return;
                }

                var reason = job.FriendlyMessage ?? job.Message ?? string.Create(CultureInfo.InvariantCulture, $"status {job.StatusCode}");
                throw new DataverseException($"System job {id}, which publishes all customizations, did not succeed: {reason}");
            }

            if (_time.GetElapsedTime(started) >= JobWaitLimit)
            {
                throw new DataverseException(
                    $"System job {id}, which publishes all customizations, is still running after {JobWaitLimit.TotalMinutes:0} minutes; follow it under system jobs in the environment.");
            }

            await Task.Delay(JobPollInterval, _time, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class StartedJob
    {
        [JsonPropertyName("AsyncOperationId")]
        public Guid AsyncOperationId { get; set; }
    }

    private sealed class JobRecord
    {
        [JsonPropertyName("statecode")]
        public int StateCode { get; set; }

        [JsonPropertyName("statuscode")]
        public int StatusCode { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("friendlymessage")]
        public string? FriendlyMessage { get; set; }
    }
}

/// <summary>What to publish.</summary>
public sealed record PublishRequest
{
    /// <summary>Gets the logical names of the tables.</summary>
    public IReadOnlyList<string> Tables { get; init; } = [];

    /// <summary>Gets the names of the global choices.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Gets the names of the web resources, such as <c>cts_/scripts/main.js</c>.</summary>
    public IReadOnlyList<string> WebResources { get; init; } = [];

    /// <summary>Gets the unique names of the model-driven apps, such as <c>cts_sales</c>.</summary>
    public IReadOnlyList<string> Apps { get; init; } = [];
}

/// <summary>What was published, or would be.</summary>
/// <param name="Tables">The logical names of the tables.</param>
/// <param name="Choices">The names of the global choices.</param>
/// <param name="WebResources">The names of the web resources.</param>
/// <param name="Apps">The unique names of the apps.</param>
/// <param name="Drafts">
/// The drafts of forms, views, charts and web resources that went live, read just before
/// publishing. Drafts of columns, table properties, the ribbon, choices and apps are not listed.
/// </param>
public sealed record PublishResult(
    IReadOnlyList<string> Tables,
    IReadOnlyList<string> Choices,
    IReadOnlyList<string> WebResources,
    IReadOnlyList<string> Apps,
    IReadOnlyList<Draft> Drafts);
