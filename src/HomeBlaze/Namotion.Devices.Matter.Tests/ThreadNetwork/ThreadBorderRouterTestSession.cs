using System.Text.Json.Nodes;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.ThreadNetwork;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

/// <summary>
/// A running <see cref="MatterController"/> with a fake Matter server, which stores the datasets it gets in a default
/// and in named entries like matterjs-server, and a Thread border router URL. The interval between checks passes only with <see cref="Time"/>.
/// </summary>
internal sealed class ThreadBorderRouterTestSession : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly List<string> _sentDatasets = [];
    private readonly List<string> _writtenEntryIds = [];
    private readonly Dictionary<string, string?> _namedEntries = [];
    private readonly List<string> _credentialCommands = [];
    private readonly RecordingLogger<MatterController> _logger;
    private int _connectionCount;

    private ThreadBorderRouterTestSession(FakeMatterServer server, MatterController controller, RecordingLogger<MatterController> logger)
    {
        Server = server;
        Controller = controller;
        _logger = logger;
        Time = new ThreadBorderRouterTimeProvider();
        controller.ThreadBorderRouter.TimeProvider = Time;
        server.ServerInfo!["thread_credentials_set"] = false;
        server.Handler = Handle;
    }

    public FakeMatterServer Server { get; }

    public MatterController Controller { get; }

    /// <summary>Gets the log entries, each with the text of its exception.</summary>
    public IReadOnlyList<(LogLevel Level, string Text)> LogEntries
        => _logger.Entries.Select(entry => (entry.Level, $"{entry.Message} {entry.Exception}")).ToArray();

    public ThreadBorderRouterTimeProvider Time { get; }

    /// <summary>Gets how many times the controller connected to the server, by its <c>start_listening</c> requests.</summary>
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>Gets or sets the extended PAN ID of the server's default entry, or null when it has none.</summary>
    public string? ServerExtendedPanId { get; set; }

    /// <summary>Gets or sets a command the server does not answer, or null when it answers every one.</summary>
    public string? UnansweredCommand { get; set; }

    /// <summary>Gets or sets what runs on the server directly before it answers <c>get_all_credentials</c>.</summary>
    public Action? BeforeCredentialsAnswer { get; set; }

    /// <summary>Gets or sets the discovery capabilities of the code that <c>parse_onboarding_payload</c> decodes, or null for a manual code.</summary>
    public int? CodeCapabilities { get; set; } = 4;

    /// <summary>Gets or sets whether the server answers <c>get_all_credentials</c> with an error.</summary>
    public bool HasCredentialsError { get; set; }

    /// <summary>Gets or sets the error the server answers <c>set_thread_dataset</c> with, or null to accept it.</summary>
    public string? SetDatasetError { get; set; }

    /// <summary>Gets the ID of the entry of each write, <c>default</c> when the write named none.</summary>
    public IReadOnlyList<string> WrittenEntryIds
    {
        get
        {
            lock (_lock)
            {
                return _writtenEntryIds.ToArray();
            }
        }
    }

    /// <summary>Gets the commands the server got for credentials, as another client could change them too.</summary>
    public IReadOnlyList<string> CredentialCommands
    {
        get
        {
            lock (_lock)
            {
                return _credentialCommands.ToArray();
            }
        }
    }

    public IReadOnlyList<string> SentDatasets
    {
        get
        {
            lock (_lock)
            {
                return _sentDatasets.ToArray();
            }
        }
    }

    /// <summary>Creates a session whose controller is not started yet.</summary>
    public static async Task<ThreadBorderRouterTestSession> CreateAsync(string? borderRouterUrl)
    {
        var server = await FakeMatterServer.StartAsync();
        var logger = new RecordingLogger<MatterController>();
        var controller = new MatterController(logger) { ServerUrl = server.Url.ToString(), ThreadBorderRouterUrl = borderRouterUrl };

        // The initializer adds the attributes by which HomeBlaze finds the configuration properties to save.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        ((IInterceptorSubject)controller).Context.AddFallbackContext(context);
        return new ThreadBorderRouterTestSession(server, controller, logger);
    }

    /// <summary>Creates a session with a controller that is connected to the Matter server.</summary>
    public static async Task<ThreadBorderRouterTestSession> StartAsync(string? borderRouterUrl)
    {
        var session = await CreateAsync(borderRouterUrl);
        await session.StartControllerAsync();
        return session;
    }

    public async Task StartControllerAsync()
    {
        await Controller.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Controller.Status == HomeBlaze.Abstractions.ServiceStatus.Running, () => Controller.StatusMessage);
    }

    /// <summary>Makes the interval between checks pass until the condition holds, because a check may still run when it passes.</summary>
    public Task CheckUntilAsync(Func<bool> condition) => AsyncTestHelpers.WaitUntilAsync(() =>
    {
        if (condition())
        {
            return true;
        }

        Time.Advance(ThreadBorderRouterMonitor.CheckInterval);
        return false;
    }, () => $"Problem: {Controller.ThreadProblem}, sent datasets: {SentDatasets.Count}");

    /// <summary>Adds or changes a named entry as another client would; without an extended PAN ID, the server cannot read its dataset.</summary>
    public void ChangeNamedEntry(string id, string? extendedPanId)
    {
        lock (_lock)
        {
            _namedEntries[id] = extendedPanId;
        }
    }

    /// <summary>Removes a named entry as another client would.</summary>
    public void RemoveNamedEntry(string id)
    {
        lock (_lock)
        {
            _namedEntries.Remove(id);
        }
    }

    /// <summary>
    /// Waits until the checks wait for the interval to pass after the first check, which ran when the controller
    /// connected. Only for a session that was started with a border router URL.
    /// </summary>
    public Task WaitForIdleChecksAsync() => AsyncTestHelpers.WaitUntilAsync(() => Time.WaitCount == 1, () => $"Waits: {Time.WaitCount}");

    /// <summary>Lets the interval pass once while the checks are idle and waits until the check has ended.</summary>
    public async Task CheckOnceAsync()
    {
        var waitCount = Time.WaitCount;
        Time.Advance(ThreadBorderRouterMonitor.CheckInterval);
        await AsyncTestHelpers.WaitUntilAsync(() => Time.WaitCount > waitCount);
    }

    /// <summary>
    /// Stops the controller while it applies an event of the server, so that it neither ends its connection nor notices
    /// that it is lost.
    /// </summary>
    /// <returns>The gate that lets the controller go on.</returns>
    public async Task<TaskCompletionSource> StopEventsAsync()
    {
        const string Marker = "stopped";
        var isStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Controller.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MatterController.ServerVersion) && Controller.ServerVersion == Marker)
            {
                isStopped.TrySetResult();

                // Bounded, so that a broken test cannot keep the controller from stopping.
                resume.Task.Wait(TestTimeouts.Default);
            }
        };

        var serverInfo = Server.ServerInfo!.DeepClone().AsObject();
        serverInfo["sdk_version"] = Marker;
        await Server.SendEventAsync("server_info_updated", serverInfo);
        await isStopped.Task.WaitAsync(TestTimeouts.Default);
        return resume;
    }

    /// <summary>Gets what the session disposes after the controller and the server, such as a fake border router.</summary>
    public List<IAsyncDisposable> Disposables { get; } = [];

    public async ValueTask DisposeAsync()
    {
        await Controller.StopAsync(CancellationToken.None);
        Controller.Dispose();
        await Server.DisposeAsync();
        foreach (var disposable in Disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private JsonNode? Handle(JsonObject request)
    {
        var command = request["command"]!.GetValue<string>();
        if (command.Contains("credentials", StringComparison.Ordinal) || command.Contains("thread", StringComparison.Ordinal))
        {
            lock (_lock)
            {
                _credentialCommands.Add(command);
            }
        }

        Server.LeaveUnansweredRequestsOpen = command == UnansweredCommand;
        if (command == UnansweredCommand)
        {
            return null;
        }

        switch (command)
        {
            case "start_listening":
                Interlocked.Increment(ref _connectionCount);
                return new JsonArray();
            case "get_all_credentials":
                BeforeCredentialsAnswer?.Invoke();
                return GetCredentials();
            case "commission_with_code":
                return Commission(request["args"]!["thread_dataset_id"]?.GetValue<string>());
            case "parse_onboarding_payload":
                return CodeCapabilities is { } capabilities
                    ? new JsonObject
                    {
                        ["type"] = "qr",
                        ["payloads"] = new JsonArray(new JsonObject
                        {
                            ["setup_pin_code"] = 20202021, ["discriminator"] = 3840, ["vendor_id"] = 0xFFF1, ["product_id"] = 0x8000,
                            ["discovery_capabilities"] = capabilities
                        })
                    }
                    : new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021, ["short_discriminator"] = 15 };
            case "set_thread_dataset":
                return StoreDataset(request["args"]!["dataset"]!.GetValue<string>(), request["args"]!["id"]?.GetValue<string>());
            default:
                return null;
        }
    }

    /// <summary>Commissions node 9, and rejects an unknown entry ID before that, as matterjs-server does.</summary>
    private JsonObject Commission(string? threadDatasetId)
    {
        lock (_lock)
        {
            if (threadDatasetId is not null && !_namedEntries.ContainsKey(threadDatasetId))
            {
                throw new FakeMatterServerErrorException(new JsonObject
                {
                    ["error_code"] = 8, ["details"] = $"Unknown thread_dataset_id: {threadDatasetId}"
                });
            }
        }

        return new JsonObject { ["node_id"] = 9, ["available"] = true, ["attributes"] = new JsonObject(), ["endpoint_parents"] = new JsonObject() };
    }

    private JsonObject GetCredentials()
    {
        if (HasCredentialsError)
        {
            throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 0, ["details"] = "failed" });
        }

        var entry = new JsonObject { ["id"] = "default" };
        if (ServerExtendedPanId is { } extendedPanId)
        {
            entry["extPanId"] = extendedPanId;
        }

        var entries = new JsonArray(entry);
        lock (_lock)
        {
            foreach (var (namedId, namedExtendedPanId) in _namedEntries)
            {
                var named = new JsonObject { ["id"] = namedId };
                if (namedExtendedPanId is not null)
                {
                    named["extPanId"] = namedExtendedPanId;
                }

                entries.Add((JsonNode)named);
            }
        }

        return new JsonObject { ["wifi"] = new JsonArray(), ["thread"] = entries };
    }

    private JsonObject StoreDataset(string dataset, string? id)
    {
        if (SetDatasetError is { } error)
        {
            // Quotes the dataset, as a server could.
            throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 8, ["details"] = $"{error}: {dataset}" });
        }

        var extendedPanId = ThreadDataset.TryParse(dataset)!.ExtendedPanId;
        lock (_lock)
        {
            _sentDatasets.Add(dataset);
            _writtenEntryIds.Add(id ?? "default");
            if (id is not null)
            {
                _namedEntries[id] = extendedPanId;
            }
        }

        // Like matterjs-server, which reports only whether the default entry is set.
        var serverInfo = Server.ServerInfo!.DeepClone().AsObject();
        if (id is null)
        {
            ServerExtendedPanId = extendedPanId;
            serverInfo["thread_credentials_set"] = true;
            Server.ServerInfo["thread_credentials_set"] = true;
        }

        _ = Server.SendEventAsync("server_info_updated", serverInfo);
        return [];
    }
}
