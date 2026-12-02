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
public partial class AgentTestRoot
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

// A plain subclass: it adds no intercepted properties, so it needs no generated code and avoids
// cross-assembly subject inheritance in the generator.
public class FakeAgent : LlmAgentBase
{
    public FakeAgent(AgentServices services, ILogger? logger = null, IReadOnlyList<AgentBackendTool>? supportedBackendTools = null)
        : base(services, logger ?? NullLogger.Instance, supportedBackendTools)
    {
    }

    public Func<AgentTurnRequest, IProgress<AgentTurnUpdate>, CancellationToken, Task<AgentTurnResult>> Handler { get; set; } =
        (_, _, _) => Task.FromResult(new AgentTurnResult("[quiet] nothing new", null, null));

    public List<AgentTurnRequest> Requests { get; } = [];

    /// <summary>Runs while the agent starts, after its storage is loaded and before it is published as started.</summary>
    public Func<CancellationToken, Task>? StartingHandler { get; set; }

    public int ResetCount { get; private set; }

    /// <summary>Runs as the upkeep after an answered chat turn.</summary>
    public Func<CancellationToken, Task>? ChatTurnCompletedHandler { get; set; }

    protected override Task<AgentTurnResult> ExecuteTurnAsync(AgentTurnRequest request, IProgress<AgentTurnUpdate> progress, CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(request);
        }

        return Handler(request, progress, cancellationToken);
    }

    protected override Task OnStartingAsync(CancellationToken cancellationToken) =>
        StartingHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;

    protected override Task OnChatTurnCompletedAsync(CancellationToken cancellationToken) =>
        ChatTurnCompletedHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;

    protected override Task ResetSessionAsync(CancellationToken cancellationToken)
    {
        ResetCount++;
        return Task.CompletedTask;
    }
}

internal sealed class TestAgentToolSource : IAgentToolSource
{
    private readonly Func<IInterceptorSubject> _root;

    public TestAgentToolSource(Func<IInterceptorSubject> root) => _root = root;

    /// <summary>The access policy of the last tools created.</summary>
    public IMcpAccessPolicy? LastAccessPolicy { get; private set; }

    public IReadOnlyList<McpToolInfo> CreateTools(bool isReadOnly, IMcpAccessPolicy accessPolicy)
    {
        LastAccessPolicy = accessPolicy;
        var configuration = new McpServerConfiguration
        {
            PathProvider = new StateAttributePathProvider(),
            PathPrefix = "/",
            AccessPolicy = isReadOnly ? new ReadOnlyModeAccessPolicy(accessPolicy) : accessPolicy
        };
        return new McpToolFactory(_root, configuration).CreateTools();
    }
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
    /// <summary>
    /// Creates the agent services for a graph whose tools read from <paramref name="root"/>, with an authorization service
    /// over the graph of <paramref name="root"/>, or over an empty graph when the root has no registry.
    /// </summary>
    public static AgentServices CreateServices(
        AgentTestRoot root, AgentTurnTokenRegistry? tokenRegistry = null, Uri? endpoint = null, TimeProvider? timeProvider = null) =>
        new(new TestAgentToolSource(() => root),
            tokenRegistry ?? new AgentTurnTokenRegistry(),
            new FixedEndpointAddress(endpoint),
            timeProvider ?? TimeProvider.System,
            CreateAuthorizationService(root));

    private static AuthorizationService CreateAuthorizationService(AgentTestRoot root)
    {
        var context = ((IInterceptorSubject)root).Context;
        var graphContext = context.TryGetService<ISubjectRegistry>() is not null
            ? context
            : InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        return new AuthorizationService(graphContext, McpAuthorization.PathProvider, () => root);
    }
}

/// <summary>
/// A graph with a root, an agent attached under /Agent (or another name), path resolution and, unless disabled, a data directory.
/// </summary>
internal sealed class AgentTestContext<TAgent> : IAsyncDisposable
    where TAgent : LlmAgentBase
{
    private readonly string _agentName;
    private readonly List<TaskCompletionSource> _gates = [];

    private AgentTestContext(string dataDirectory, AgentTestRoot root, TAgent agent, AgentServices services, string agentName)
    {
        DataDirectory = dataDirectory;
        Root = root;
        Agent = agent;
        Services = services;
        _agentName = agentName;
    }

    public string DataDirectory { get; }

    public AgentTestRoot Root { get; }

    public TAgent Agent { get; }

    public AgentServices Services { get; }

    public static async Task<AgentTestContext<TAgent>> StartAsync(
        Func<AgentServices, TAgent> createAgent,
        Action<TAgent>? configure = null,
        Uri? endpoint = null,
        AgentTurnTokenRegistry? tokenRegistry = null,
        TimeProvider? timeProvider = null,
        string agentName = "Agent",
        bool hasDataDirectory = true)
    {
        var dataDirectory = Directory.CreateTempSubdirectory("agent-test").FullName;
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

        var root = new AgentTestRoot(context);
        context.AddService(new SubjectPathResolver(context, () => root));
        if (hasDataDirectory)
        {
            context.AddService<IDataDirectoryProvider>(new TestDataDirectory(dataDirectory));
        }

        var services = AgentTestContext.CreateServices(root, tokenRegistry, endpoint, timeProvider);
        var agent = createAgent(services);
        agent.MinRunInterval = TimeSpan.Zero;
        configure?.Invoke(agent);
        root.Children = new Dictionary<string, IInterceptorSubject> { [agentName] = agent };

        var test = new AgentTestContext<TAgent>(dataDirectory, root, agent, services, agentName);
        await test.StartAgentAsync();
        return test;
    }

    /// <summary>The path of the agent's data file with the given suffix, such as <see cref="AgentStorage.SessionSuffix"/>.</summary>
    public string GetDataFilePath(string suffix) => Path.Combine(DataDirectory, "Agents", AgentStorage.GetName("/" + _agentName) + suffix);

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
        await AsyncTestHelpers.WaitUntilAsync(() => Agent.RunCount > runCount && !Agent.IsBusy);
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
