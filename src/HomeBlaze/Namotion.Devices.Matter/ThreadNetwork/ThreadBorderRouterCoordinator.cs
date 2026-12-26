using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Commissioning;
using Namotion.Matter;

namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// Connects the Thread border router of a <see cref="MatterController"/> with its Matter connection: starts the checks
/// of each connection, shows their result and whether commissioning has a Thread dataset, and decides with the
/// configuration that was applied with a connection which Thread entry a device is commissioned with.
/// </summary>
internal sealed class ThreadBorderRouterCoordinator(MatterController controller, ILogger logger)
{
    private readonly Lock _threadDatasetLock = new();

    // The checks of the current connection: set before the connection is published and cleared after it is withdrawn.
    private volatile ThreadBorderRouterMonitor? _monitor;

    /// <summary>Gets or sets the clock of the check interval and the request timeout; set it before the controller starts.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Gets the network HomeBlaze created and has not seen turned on yet, over all connections.</summary>
    public ThreadCreatedNetwork CreatedNetwork { get; } = new();

    /// <summary>Gets the ID of the Thread entry that was passed to the server of the current connection, or null for none.</summary>
    public string? DatasetId => _monitor?.DatasetId;

    /// <summary>
    /// Starts the checks of a connection, which run until the returned monitor is disposed. Without a border router, the
    /// monitor only records that the connection has none.
    /// </summary>
    /// <param name="connection">The connection to the Matter server.</param>
    /// <param name="threadBorderRouterUrl">The URL of the border router that was applied with the connection, or null for none.</param>
    /// <param name="connectionToken">The token that ends the connection.</param>
    public ThreadBorderRouterMonitor Start(IMatterController connection, string? threadBorderRouterUrl, CancellationToken connectionToken)
    {
        CreatedNetwork.UseBorderRouter(threadBorderRouterUrl);
        var monitor = new ThreadBorderRouterMonitor(this, connection, threadBorderRouterUrl, connectionToken, TimeProvider, logger);
        _monitor = monitor;
        monitor.Start();
        return monitor;
    }

    /// <summary>Asks the checks of the current connection for a check now.</summary>
    public void RequestCheck() => _monitor?.RequestCheck();

    /// <summary>
    /// Shows whether commissioning has a Thread dataset: with a border router, HomeBlaze's entry on the server of the
    /// current connection, otherwise the server's default entry; null without server information.
    /// </summary>
    public void ShowThreadDatasetSet(MatterServerInfo? serverInfo)
    {
        // The checks and the connection loop both call this. Reading and writing under one lock makes the last call
        // show the latest value, instead of an earlier call overwriting it. The property's handlers run under the lock,
        // so they must not wait for the other writer.
        lock (_threadDatasetLock)
        {
            controller.IsThreadDatasetSet = serverInfo is null ? null : HasThreadDataset(_monitor, serverInfo);
        }
    }

    /// <summary>Shows the result of a check of the current connection.</summary>
    public void Apply(ThreadBorderRouterMonitor monitor, ThreadBorderRouterState? state, string? networkName, string? firmware, string? problem)
    {
        if (_monitor != monitor)
        {
            // The checks of an ended connection.
            return;
        }

        ShowThreadDatasetSet(monitor.Connection.ServerInfo);
        controller.ThreadNetworkName = networkName;
        controller.ThreadFirmware = firmware;
        controller.ThreadProblem = problem;

        // Last, so that whoever sees a new state sees the rest of the result too.
        controller.ThreadState = state;
    }

    /// <summary>Withdraws the checks of a connection; the monitor calls it once its checks have ended. Their result stays.</summary>
    public void Stop(ThreadBorderRouterMonitor monitor)
    {
        if (_monitor == monitor)
        {
            _monitor = null;
        }
    }

    /// <summary>
    /// Clears the result of the checks after a lost connection. A failure, such as a subscriber that throws, is logged
    /// and does not keep the controller from connecting again.
    /// </summary>
    public void Clear()
    {
        try
        {
            controller.ThreadNetworkName = null;
            controller.ThreadFirmware = null;
            controller.ThreadProblem = null;
            controller.ThreadState = null;
        }
        catch (Exception exception)
        {
            // Clearing passes no value of the border router, so the exception cannot quote the dataset.
            logger.LogWarning(exception, "The state of the Thread border router could not be cleared.");
        }
    }

    /// <summary>Plans commissioning with the Thread dataset of the connection.</summary>
    /// <exception cref="ObjectDisposedException">The connection ended.</exception>
    public MatterCommissioningPlan Plan(IMatterController connection, IReadOnlyList<MatterOnboardingPayload> payloads)
    {
        var monitor = GetMonitor(connection);
        if (!monitor.HasBorderRouter)
        {
            return MatterCommissioning.Plan(payloads, connection.ServerInfo, connection.ServerInfo.ThreadCredentialsSet, threadEntryProblem: null);
        }

        // Read once, so that the plan does not combine two states of the entry.
        var datasetId = monitor.DatasetId;
        return MatterCommissioning.Plan(payloads, connection.ServerInfo, datasetId is not null, datasetId is null ? GetThreadEntryProblem() : null);
    }

    /// <summary>Commissions a device; with a border router, a device that is not found on the network gets HomeBlaze's Thread entry.</summary>
    /// <exception cref="ObjectDisposedException">The connection ended.</exception>
    /// <exception cref="InvalidOperationException">HomeBlaze's entry is not on the server while its default entry holds a dataset, or another client removed it.</exception>
    public async Task<Namotion.Matter.MatterNode> CommissionAsync(IMatterController connection, string code, bool networkOnly, CancellationToken cancellationToken)
    {
        var monitor = GetMonitor(connection);
        var threadDatasetId = GetThreadDatasetId(monitor, networkOnly);
        try
        {
            return await connection.CommissionAsync(code, networkOnly, threadDatasetId, cancellationToken);
        }
        catch (MatterException exception) when (threadDatasetId is not null && exception.ErrorCode == MatterErrorCode.InvalidArguments &&
            exception.Message.Contains("thread_dataset_id", StringComparison.Ordinal))
        {
            // Another client removed the entry; the check writes it again.
            monitor.RequestCheck();
            throw new InvalidOperationException("HomeBlaze's Thread entry is no longer on the Matter server. Try again in a moment.", exception);
        }
    }

    /// <summary>Sets the server's default Thread dataset, which only a connection without a border router may.</summary>
    /// <exception cref="ObjectDisposedException">The connection ended.</exception>
    /// <exception cref="InvalidOperationException">The connection uses a border router.</exception>
    public Task SetThreadDatasetAsync(IMatterController connection, string dataset, CancellationToken cancellationToken)
        => GetMonitor(connection).HasBorderRouter
            ? throw new InvalidOperationException("The Thread dataset comes from the border router. Remove its URL to set one by hand.")
            : connection.SetThreadDatasetAsync(dataset, cancellationToken: cancellationToken);

    /// <summary>Gets the checks of a connection, which hold the configuration that was applied with it.</summary>
    /// <exception cref="ObjectDisposedException">The connection ended, so its checks are no longer the current ones.</exception>
    private ThreadBorderRouterMonitor GetMonitor(IMatterController connection)
        => _monitor is { } monitor && monitor.Connection == connection ? monitor : throw new ObjectDisposedException(nameof(IMatterController));

    private static bool HasThreadDataset(ThreadBorderRouterMonitor? monitor, MatterServerInfo serverInfo)
        => monitor is { HasBorderRouter: true } ? monitor.DatasetId is not null : serverInfo.ThreadCredentialsSet;

    /// <summary>
    /// Gets the Thread entry to commission with: none without a border router, on the network only, or while the
    /// server's default entry is empty, because then no Thread network can be joined by mistake.
    /// </summary>
    /// <exception cref="InvalidOperationException">HomeBlaze's entry is not on this server, but its default entry holds a dataset.</exception>
    private string? GetThreadDatasetId(ThreadBorderRouterMonitor monitor, bool networkOnly)
    {
        if (networkOnly || !monitor.HasBorderRouter)
        {
            return null;
        }

        if (monitor.DatasetId is { } datasetId)
        {
            return datasetId;
        }

        // Without an entry the server sends its default one, which can belong to another network.
        return monitor.Connection.ServerInfo.ThreadCredentialsSet ? throw new InvalidOperationException(GetThreadEntryProblem()) : null;
    }

    /// <summary>Gets why HomeBlaze's Thread entry is not on the server of the connection, for a connection without it.</summary>
    private string GetThreadEntryProblem()
    {
        const string Consequence = "so a device added over Bluetooth cannot join it";
        return controller.ThreadProblem is { } problem
            ? $"The Thread network of the border router is not on the Matter server, {Consequence}: {problem}"
            : $"The Thread network of the border router has not been passed to the Matter server yet, {Consequence}. Wait until the Matter page shows the Thread network as passed to the Matter server.";
    }
}
