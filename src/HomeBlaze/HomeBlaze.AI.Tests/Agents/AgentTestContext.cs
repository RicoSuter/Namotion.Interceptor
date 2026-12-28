using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit.Abstractions;

namespace HomeBlaze.AI.Tests.Agents;

[InterceptorSubject]
internal partial class AgentTestRoot
{
    public AgentTestRoot()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [State]
    public partial decimal Temperature { get; set; }

    [State]
    public partial decimal Humidity { get; set; }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }
}

[InterceptorSubject]
internal partial class FakeProvider : ILlmProvider
{
    public string SessionKind { get; set; } = "fake";

    public IReadOnlyList<AgentBackendTool> SupportedBackendTools { get; set; } = [];

    public string? Model { get; set; }

    public bool RequiresModel { get; set; }

    /// <summary>A state counter like the token counters of a real provider.</summary>
    [State]
    public partial long InputTokenCount { get; set; }

    public event Action? ConfigurationChanged;

    public Func<AgentTurnRequest, IProgress<AgentTurnUpdate>, CancellationToken, Task<AgentTurnResult>> Handler { get; set; } =
        (_, _, _) => Task.FromResult(new AgentTurnResult("[quiet] nothing new", null, null));

    public List<AgentTurnRequest> Requests { get; } = [];

    /// <summary>A copy of <see cref="Requests"/>, safe to read while a turn adds one: List.Add raises Count before it stores the item.</summary>
    public AgentTurnRequest[] GetRequests()
    {
        lock (Requests)
        {
            return [.. Requests];
        }
    }

    public int ResetCount { get; set; }

    public int CreatedBackendCount { get; private set; }

    /// <summary>Runs as the upkeep after an answered chat turn.</summary>
    public Func<CancellationToken, Task>? ChatTurnCompletedHandler { get; set; }

    /// <summary>Runs while a backend is created, under the agent's turn gate.</summary>
    public Func<AgentBackendContext, CancellationToken, Task>? CreatingBackendHandler { get; set; }

    public void RaiseConfigurationChanged() => ConfigurationChanged?.Invoke();

    /// <summary>Whether a handler is subscribed to <see cref="ConfigurationChanged"/>.</summary>
    public bool HasConfigurationChangedHandler => ConfigurationChanged is not null;

    public async Task<IAgentBackend> CreateBackendAsync(AgentBackendContext context, CancellationToken cancellationToken)
    {
        CreatedBackendCount++;
        if (CreatingBackendHandler is { } handler)
        {
            await handler(context, cancellationToken);
        }

        return new FakeBackend(this);
    }
}

internal sealed class FakeBackend(FakeProvider provider) : IAgentBackend
{
    public Task<AgentTurnResult> ExecuteTurnAsync(AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken)
    {
        lock (provider.Requests)
        {
            provider.Requests.Add(request);
        }

        return provider.Handler(request, progress, cancellationToken);
    }

    public Task ResetSessionAsync(CancellationToken cancellationToken)
    {
        provider.ResetCount++;
        return Task.CompletedTask;
    }

    public Task OnChatTurnCompletedAsync(CancellationToken cancellationToken) =>
        provider.ChatTurnCompletedHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;
}

internal sealed class TestAgentToolSource : IAgentToolSource
{
    private readonly Func<IInterceptorSubject> _root;

    public TestAgentToolSource(Func<IInterceptorSubject> root) => _root = root;

    /// <summary>The access policy of the last tools created.</summary>
    public IMcpAccessPolicy? LastAccessPolicy { get; private set; }

    public IReadOnlyList<McpToolInfo> CreateTools(IMcpAccessPolicy accessPolicy)
    {
        LastAccessPolicy = accessPolicy;
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            PathPrefix = "/",
            AccessPolicy = accessPolicy
        };
        return new McpToolFactory(_root, configuration).CreateTools();
    }

    public Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy) =>
        HomeBlazeAgentToolSource.CreateReadCheck(accessPolicy, _root());
}

internal sealed class FixedEndpointAddress : IAgentEndpointAddress
{
    private readonly Uri? _endpoint;

    public FixedEndpointAddress(Uri? endpoint) => _endpoint = endpoint;

    public Uri? GetAgentEndpoint() => _endpoint;
}

internal sealed class TestDataDirectory : IDataDirectoryProvider
{
    public TestDataDirectory(string dataDirectory) => DataDirectory = dataDirectory;

    public string DataDirectory { get; }
}

internal static class AgentTestContext
{
    /// <summary>The path of the provider that <see cref="StartAsync{TProvider}"/> attaches.</summary>
    public const string ProviderPath = "/Provider";

    /// <summary>
    /// Creates a context with property tracking, the registry, the lifecycle and the property attributes, and with the
    /// methods of subjects as properties when <paramref name="withMethodProperties"/> is set.
    /// </summary>
    public static IInterceptorSubjectContext CreateContext(bool withMethodProperties = false)
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        return withMethodProperties
            ? context.WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer)
            : context;
    }

    /// <summary>Creates a root on a new <see cref="CreateContext"/> with <paramref name="child"/> attached under <paramref name="name"/>.</summary>
    public static AgentTestRoot CreateRoot(string name, IInterceptorSubject child)
    {
        var root = new AgentTestRoot(CreateContext());
        root.Children = new Dictionary<string, IInterceptorSubject> { [name] = child };
        return root;
    }

    /// <summary>
    /// Creates the agent services for a graph whose tools read from <paramref name="root"/>, or come from
    /// <paramref name="toolSource"/> when set, with an authorization service over the graph of <paramref name="root"/>,
    /// or over an empty graph when the root has no registry.
    /// </summary>
    public static AgentServices CreateServices(
        AgentTestRoot root,
        AgentTurnTokenRegistry? tokenRegistry = null,
        Uri? endpoint = null,
        TimeProvider? timeProvider = null,
        IAgentToolSource? toolSource = null) =>
        new(toolSource ?? new TestAgentToolSource(() => root),
            tokenRegistry ?? new AgentTurnTokenRegistry(),
            new FixedEndpointAddress(endpoint),
            timeProvider ?? TimeProvider.System,
            CreateAuthorizationService(root));

    /// <summary>Creates an authorization service over the graph of <paramref name="root"/>, or over an empty graph when the root has no registry.</summary>
    public static AuthorizationService CreateAuthorizationService(AgentTestRoot root)
    {
        var context = ((IInterceptorSubject)root).Context;
        var graphContext = context.TryGetService<ISubjectRegistry>() is not null
            ? context
            : InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        return new AuthorizationService(graphContext, () => root);
    }

    /// <summary>Creates an agent that is not attached to a graph.</summary>
    public static LlmAgent CreateAgent(AgentServices services, ILogger<LlmAgent>? logger = null) =>
        new(services, logger ?? NullLogger<LlmAgent>.Instance);

    /// <summary>Starts an agent on a new <see cref="FakeProvider"/>.</summary>
    public static Task<AgentTestContext<FakeProvider>> StartAsync(
        Action<LlmAgent>? configure = null, TimeProvider? timeProvider = null, AgentTestOptions? options = null) =>
        StartAsync(new FakeProvider(), configure, timeProvider, options);

    /// <summary>Starts an agent on a new <see cref="FakeProvider"/>, which <paramref name="configure"/> gets as well.</summary>
    public static Task<AgentTestContext<FakeProvider>> StartAsync(
        Action<LlmAgent, FakeProvider> configure, TimeProvider? timeProvider = null, AgentTestOptions? options = null)
    {
        var provider = new FakeProvider();
        return StartAsync(provider, agent => configure(agent, provider), timeProvider, options);
    }

    /// <summary>
    /// Starts an agent whose <see cref="LlmAgent.ProviderPath"/> is <see cref="ProviderPath"/>, where
    /// <paramref name="provider"/> is attached; <paramref name="configure"/> runs after the path is set.
    /// </summary>
    public static Task<AgentTestContext<TProvider>> StartAsync<TProvider>(
        TProvider provider, Action<LlmAgent>? configure = null, TimeProvider? timeProvider = null, AgentTestOptions? options = null)
        where TProvider : IInterceptorSubject, ILlmProvider =>
        AgentTestContext<TProvider>.StartAsync(provider, configure, timeProvider, options ?? new AgentTestOptions());
}

/// <summary>The settings of an <see cref="AgentTestContext{TProvider}"/> that most tests leave at their defaults.</summary>
internal sealed record AgentTestOptions
{
    public ILogger<LlmAgent>? Logger { get; init; }

    /// <summary>The tools of the agent's turns; by default the tools of the graph.</summary>
    public IAgentToolSource? ToolSource { get; init; }

    public Uri? Endpoint { get; init; }

    public AgentTurnTokenRegistry? TokenRegistry { get; init; }

    public bool HasDataDirectory { get; init; } = true;

    /// <summary>Whether the methods of the subjects are registered as members, such as the operations of the agent.</summary>
    public bool HasMethodProperties { get; init; }

    /// <summary>The custom roles of an <see cref="Authorization.Authorization"/> attached under /Authorization; none when null.</summary>
    public AuthorizationRole[]? CustomRoles { get; init; }
}

/// <summary>
/// A graph with a root, an agent attached under /Agent, path resolution and, unless disabled, a data directory.
/// </summary>
internal sealed class AgentTestContext<TProvider> : IAsyncDisposable
    where TProvider : IInterceptorSubject, ILlmProvider
{
    private const string AgentName = "Agent";

    private readonly List<TaskCompletionSource> _gates = [];

    private AgentTestContext(string dataDirectory, AgentTestRoot root, LlmAgent agent, TProvider provider, AgentServices services)
    {
        DataDirectory = dataDirectory;
        Root = root;
        Agent = agent;
        Provider = provider;
        Services = services;
    }

    public string DataDirectory { get; }

    public AgentTestRoot Root { get; }

    public LlmAgent Agent { get; }

    public TProvider Provider { get; }

    public AgentServices Services { get; }

    internal static async Task<AgentTestContext<TProvider>> StartAsync(
        TProvider provider, Action<LlmAgent>? configure, TimeProvider? timeProvider, AgentTestOptions options)
    {
        var dataDirectory = Directory.CreateTempSubdirectory("agent-test").FullName;
        var context = AgentTestContext.CreateContext(options.HasMethodProperties);
        var root = new AgentTestRoot(context);
        context.AddService(new SubjectPathResolver(context, () => root));
        if (options.HasDataDirectory)
        {
            context.AddService<IDataDirectoryProvider>(new TestDataDirectory(dataDirectory));
        }

        var services = AgentTestContext.CreateServices(root, options.TokenRegistry, options.Endpoint, timeProvider, options.ToolSource);
        var agent = AgentTestContext.CreateAgent(services, options.Logger);
        agent.MinRunInterval = TimeSpan.Zero;
        agent.ProviderPath = AgentTestContext.ProviderPath;
        configure?.Invoke(agent);
        var children = new Dictionary<string, IInterceptorSubject>
        {
            [AgentName] = agent,
            [AgentTestContext.ProviderPath.TrimStart('/')] = provider
        };
        if (options.CustomRoles is { } customRoles)
        {
            var authorization = new Authorization.Authorization();
            authorization.ReplaceRoles(customRoles);
            children["Authorization"] = authorization;
        }

        root.Children = children;

        var test = new AgentTestContext<TProvider>(dataDirectory, root, agent, provider, services);
        await test.StartAgentAsync();
        return test;
    }

    /// <summary>The path of the agent's data file with the given suffix, such as <see cref="AgentStorage.LegacySessionSuffix"/>.</summary>
    public string GetDataFilePath(string suffix) => Path.Combine(DataDirectory, "Agents", AgentStorage.GetName("/" + AgentName) + suffix);

    /// <summary>Opens the given gates when the context is disposed, before it stops the agent.</summary>
    /// <remarks>
    /// Register every gate that a turn, an upkeep or a start waits on without observing cancellation, so that a test
    /// which fails while one is closed still stops the agent and reports its own failure.
    /// </remarks>
    public void ReleaseOnDispose(params TaskCompletionSource[] gates) => _gates.AddRange(gates);

    public Task StopAgentAsync() => ((IHostedService)Agent).StopAsync(CancellationToken.None);

    /// <summary>Stops the agent if it runs, starts it again and waits until it finished starting.</summary>
    public async Task RestartAgentAsync()
    {
        await StopAgentAsync();
        await StartAgentAsync();
    }

    /// <summary>Starts a background run and waits until it is counted and the agent is no longer busy.</summary>
    public async Task RunNowAndWaitAsync()
    {
        var runCount = Agent.RunCount;
        Agent.RunNow();
        // The agent writes the status of the ended run only after it is no longer busy.
        await AsyncTestHelpers.WaitUntilAsync(
            () => Agent.RunCount > runCount && !Agent.IsBusy && Agent.StatusMessage != LlmAgent.BackgroundRunStatusMessage);
    }

    /// <summary>Waits until the running turn has ended with <paramref name="status"/>.</summary>
    /// <remarks>
    /// The status and its message are two writes, so a wait on the status alone can resume before the message is
    /// written; the turn ends after both.
    /// </remarks>
    public Task WaitUntilTurnEndedAsync(ServiceStatus status) =>
        AsyncTestHelpers.WaitUntilAsync(
            () => Agent.Status == status && !Agent.IsBusy,
            () => $"The turn should end with status {status}, but the status is {Agent.Status} ({Agent.StatusMessage}) and the agent is {(Agent.IsBusy ? "busy" : "not busy")}.");

    /// <summary>Writes the timeline entries and the status of the agent to the test output.</summary>
    public void WriteTimeline(ITestOutputHelper output)
    {
        foreach (var entry in Agent.Timeline.Entries)
        {
            output.WriteLine($"{entry.Kind}: {entry.Text} (duration {entry.Duration}, tool calls: {string.Join(", ", entry.ToolCalls.Select(call => $"{call.Name}({call.Arguments}) error={call.IsError} result={call.ResultPreview}"))})");
        }

        output.WriteLine($"Status: {Agent.Status}, message: {Agent.StatusMessage}");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var gate in _gates)
        {
            gate.TrySetResult();
        }

        try
        {
            // Bounded so that a stop that hangs fails the test instead of the test run.
            await StopAgentAsync().WaitAsync(TestTimeouts.Default);
        }
        catch (TimeoutException exception)
        {
            TryDeleteDataDirectory();
            throw new TimeoutException(
                "The agent did not stop. A turn may wait on a gate of the test that is not passed to ReleaseOnDispose.", exception);
        }
        catch
        {
            TryDeleteDataDirectory();
            throw;
        }

        Directory.Delete(DataDirectory, recursive: true);
    }

    // After a failed stop the agent may still hold its files open, which must not replace the failure of the stop.
    private void TryDeleteDataDirectory()
    {
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Left in the temporary directory of the operating system.
        }
    }

    private async Task StartAgentAsync()
    {
        await ((IHostedService)Agent).StartAsync(CancellationToken.None);
        // The status is written before its message, which every started status has, so both are waited for.
        await AsyncTestHelpers.WaitUntilAsync(
            () => Agent.Status is not (ServiceStatus.Stopped or ServiceStatus.Starting) && Agent.StatusMessage is not null,
            message: "The agent should finish starting.");
    }
}
