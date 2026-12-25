using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Commissioning;
using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>
/// Connects the Thread border router of a <see cref="MatterController"/> with its commissioning: runs the checks, shows
/// their result and whether commissioning has a Thread dataset, and picks the Thread entry a device is commissioned with.
/// </summary>
internal sealed class ThreadBorderRouterCoordinator
{
    private readonly MatterController _controller;
    private readonly Lock _threadDatasetLock = new();

    public ThreadBorderRouterCoordinator(MatterController controller, ILogger logger)
    {
        _controller = controller;
        Monitor = new ThreadBorderRouterMonitor(controller, this, logger);
    }

    /// <summary>Gets the checks of the Thread border router.</summary>
    public ThreadBorderRouterMonitor Monitor { get; }

    /// <inheritdoc cref="ThreadBorderRouterMonitor.RequestCheck"/>
    public void RequestCheck() => Monitor.RequestCheck();

    /// <inheritdoc cref="ThreadBorderRouterMonitor.RunAsync"/>
    public Task RunAsync(CancellationToken stoppingToken) => Monitor.RunAsync(stoppingToken);

    /// <summary>
    /// Shows whether commissioning has a Thread dataset: with a border router, HomeBlaze's entry on the server of the
    /// current connection, otherwise the server's default entry.
    /// </summary>
    public void ShowThreadDatasetSet()
    {
        // The Thread checks and the connection loop both call this. Reading and writing under one lock makes the last
        // call show the latest value, instead of an earlier call overwriting it. The property's handlers run under the
        // lock, so they must not wait for the other writer.
        lock (_threadDatasetLock)
        {
            var session = _controller.Session;
            _controller.IsThreadDatasetSet = session.Connection is { } connection ? HasThreadDataset(session, connection) : null;
        }
    }

    /// <summary>Clears the state of the Thread border router.</summary>
    public void Clear() => Apply(null, null, null, null);

    /// <summary>Shows the result of a check.</summary>
    public void Apply(ThreadBorderRouterState? state, string? networkName, string? firmware, string? problem)
    {
        ShowThreadDatasetSet();
        _controller.ThreadNetworkName = networkName;
        _controller.ThreadFirmware = firmware;
        _controller.ThreadProblem = problem;

        // Last, so that whoever sees a new state sees the rest of the result too.
        _controller.ThreadState = state;
    }

    /// <summary>Plans commissioning with the Thread dataset of the session.</summary>
    public MatterCommissioningPlan Plan(MatterSession session, IMatterController connection, IReadOnlyList<MatterOnboardingPayload> payloads)
        => MatterCommissioning.Plan(payloads, connection.ServerInfo,
            HasThreadDataset(session, connection), session.ThreadBorderRouterUrl is null ? null : GetThreadEntryProblem(session, connection));

    /// <summary>Commissions a device; with a border router, a device that is not found on the network gets HomeBlaze's Thread entry.</summary>
    /// <exception cref="InvalidOperationException">HomeBlaze's entry is not on the server while its default entry holds a dataset, or another client removed it.</exception>
    public async Task<Namotion.Matter.MatterNode> CommissionAsync(
        MatterSession session, IMatterController connection, string code, bool networkOnly, CancellationToken cancellationToken)
    {
        var threadDatasetId = GetThreadDatasetId(session, connection, networkOnly);
        try
        {
            return await connection.CommissionAsync(code, networkOnly, threadDatasetId, cancellationToken);
        }
        catch (MatterException exception) when (threadDatasetId is not null && exception.ErrorCode == MatterErrorCode.InvalidArguments &&
            exception.Message.Contains("thread_dataset_id", StringComparison.Ordinal))
        {
            // Another client removed the entry; the check writes it again.
            Monitor.RequestCheck();
            throw new InvalidOperationException("HomeBlaze's Thread entry is no longer on the Matter server. Try again in a moment.", exception);
        }
    }

    /// <summary>Gets whether commissioning has a Thread dataset on the server of this connection.</summary>
    public bool HasThreadDataset(MatterSession session, IMatterController connection)
        => session.ThreadBorderRouterUrl is null
            ? connection.ServerInfo.ThreadCredentialsSet
            : Monitor.GetDatasetId(connection) is not null;

    /// <summary>
    /// Gets the Thread entry to commission with: none without a border router, on the network only, or while the
    /// server's default entry is empty, because then no Thread network can be joined by mistake.
    /// </summary>
    /// <exception cref="InvalidOperationException">HomeBlaze's entry is not on this server, but its default entry holds a dataset.</exception>
    private string? GetThreadDatasetId(MatterSession session, IMatterController connection, bool networkOnly)
    {
        if (networkOnly || session.ThreadBorderRouterUrl is null)
        {
            return null;
        }

        if (GetThreadEntryProblem(session, connection) is not { } problem)
        {
            return Monitor.GetDatasetId(connection);
        }

        // Without an entry the server sends its default one, which can belong to another network.
        return connection.ServerInfo.ThreadCredentialsSet ? throw new InvalidOperationException(problem) : null;
    }

    /// <summary>Gets why HomeBlaze's Thread entry is not on the server of this connection, or null when it is.</summary>
    private string? GetThreadEntryProblem(MatterSession session, IMatterController connection)
    {
        if (session.Connection == connection && Monitor.GetDatasetId(connection) is not null)
        {
            return null;
        }

        const string Consequence = "so a device added over Bluetooth cannot join it";
        return _controller.ThreadProblem is { } problem
            ? $"The Thread network of the border router is not on the Matter server, {Consequence}: {problem}"
            : $"The Thread network of the border router has not been passed to the Matter server yet, {Consequence}. Wait until the Matter page shows the Thread network as passed to the Matter server.";
    }
}
