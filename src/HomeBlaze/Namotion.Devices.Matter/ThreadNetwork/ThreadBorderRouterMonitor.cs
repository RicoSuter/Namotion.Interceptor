using System.Globalization;
using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Runtime;
using Namotion.Matter;

namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// Checks the Thread border router while one Matter connection lasts: shows its state, creates its network when neither
/// it nor the Matter server has one, and passes its dataset to the Matter server of that connection. It writes to the
/// border router only to create that network and to turn on a network HomeBlaze created. Disposing it ends the checks.
/// </summary>
internal sealed class ThreadBorderRouterMonitor : IAsyncDisposable
{
    /// <summary>How long to wait between two checks, also after a failed one.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    // The channel Home Assistant uses too, between the common Wi-Fi channels 1, 6 and 11.
    private const int DefaultChannel = 15;

    private readonly ThreadBorderRouterCoordinator _coordinator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly string? _url;
    private readonly ThreadDatasetSync _datasetSync;

    // Canceled at once when a configuration change ends the connection, while the linked source below follows only
    // through a callback; the checks read it to discard a result that is outdated.
    private readonly CancellationToken _connectionToken;
    private readonly CancellationTokenSource _cancellation;

    // Holds at most one request, so requests during a check lead to one further check.
    private readonly Channel<bool> _checkRequests = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    // One client per connection, so its connections to the border router are reused between checks; null without a valid URL.
    private readonly ThreadBorderRouterClient? _client;

    private Task _checks = Task.CompletedTask;
    private string? _loggedProblem;

    /// <param name="coordinator">The coordinator that shows the results.</param>
    /// <param name="connection">The connection to the Matter server.</param>
    /// <param name="url">The URL of the border router that was applied with the connection, or null for none.</param>
    /// <param name="connectionToken">The token that ends the connection.</param>
    /// <param name="timeProvider">The clock of the check interval and the request timeout.</param>
    /// <param name="logger">The logger.</param>
    public ThreadBorderRouterMonitor(
        ThreadBorderRouterCoordinator coordinator,
        IMatterController connection,
        string? url,
        CancellationToken connectionToken,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _coordinator = coordinator;
        _connectionToken = connectionToken;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(connectionToken);
        _timeProvider = timeProvider;
        _logger = logger;
        _url = url;
        Connection = connection;
        _datasetSync = new ThreadDatasetSync(connection, logger);
        if (MatterServerUrl.TryParseThreadBorderRouter(url, out var parsedUrl))
        {
            _client = new ThreadBorderRouterClient(parsedUrl, timeProvider);
        }
    }

    /// <summary>Gets the connection to the Matter server whose checks these are.</summary>
    public IMatterController Connection { get; }

    /// <summary>Gets whether a border router was configured with the connection.</summary>
    public bool HasBorderRouter => _url is not null;

    /// <summary>Gets the ID of the Thread entry that was passed to the server of the connection, or null for none.</summary>
    public string? DatasetId => _datasetSync.EntryId;

    /// <summary>Starts the checks: one now, then one on every request and every <see cref="CheckInterval"/>.</summary>
    public void Start()
    {
        if (_url is not null)
        {
            // On the thread pool, so that the first check does not run on the caller's thread.
            _checks = Task.Run(() => RunAsync(_cancellation.Token), CancellationToken.None);
        }
    }

    /// <summary>Asks for a check now; a check that runs is followed by one more.</summary>
    public void RequestCheck() => _checkRequests.Writer.TryWrite(true);

    /// <summary>Ends the checks, waits until a running check has ended and withdraws them; their result stays until the connection loop clears it.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _cancellation.CancelAsync();
            await _checks;
        }
        finally
        {
            _coordinator.Stop(this);
            _client?.Dispose();
            _cancellation.Dispose();
        }
    }

    /// <summary>Checks until the token is canceled. An unexpected error is logged and ends only the check, never the loop.</summary>
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunCheckAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                // Such as a subscriber of a property that failed. Only the type: the message could contain the dataset.
                // Caught also once the connection ended, so that ending the checks never fails.
                LogProblem($"The Thread border router could not be checked ({exception.GetType().Name}).");
            }

            await WaitAsync(cancellationToken);
        }
    }

    private async Task RunCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await CheckAsync(cancellationToken);
        }
        catch (Exception) when (IsEnded(cancellationToken))
        {
            // The connection ended. Whatever this check found is outdated.
        }
        catch (ThreadBorderRouterException exception)
        {
            ShowProblem(exception.Message);
        }
        catch (Exception exception)
        {
            // Only the type: the message of an unexpected exception could contain the dataset.
            ShowProblem($"The Thread border router could not be checked ({exception.GetType().Name}).");
        }
    }

    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        var client = _client ?? throw new ThreadBorderRouterException(
            $"The URL of the Thread border router is not valid. {MatterServerUrl.GetThreadBorderRouterError(_url)}");

        string? serverProblem = null;
        var dataset = await client.GetActiveDatasetAsync(cancellationToken);
        if (dataset is null)
        {
            (dataset, serverProblem) = await CreateNetworkAsync(client, cancellationToken);
        }

        // Before the state, so that neither a failing state request nor an unknown state keeps the dataset from the server.
        if (dataset is not null)
        {
            serverProblem = await _datasetSync.SendAsync(dataset, cancellationToken);
        }

        var (state, stateProblem) = await GetStateAsync(client, dataset, cancellationToken);
        var (firmware, firmwareProblem) = await GetFirmwareAsync(client, cancellationToken);

        // Nothing of a check whose connection ended by now may be shown.
        if (IsEnded(cancellationToken))
        {
            throw new OperationCanceledException(cancellationToken);
        }

        var problem = serverProblem ?? stateProblem ?? firmwareProblem;
        _coordinator.Apply(this, state, dataset?.NetworkName, firmware, problem);
        LogProblem(problem);
    }

    /// <summary>
    /// Gets the state, after turning Thread on when it is off with a network HomeBlaze created. A failure does not keep
    /// the check from showing the rest.
    /// </summary>
    private async Task<(ThreadBorderRouterState? State, string? Problem)> GetStateAsync(
        ThreadBorderRouterClient client, ThreadDataset? dataset, CancellationToken cancellationToken)
    {
        try
        {
            var state = await client.GetStateAsync(cancellationToken);
            if (dataset is null)
            {
                return (state, null);
            }

            var createdNetwork = _coordinator.CreatedNetwork;
            if (state != ThreadBorderRouterState.Disabled)
            {
                if (createdNetwork.TryMatch(dataset))
                {
                    createdNetwork.Forget();
                }

                return (state, null);
            }

            // Any other network may have been turned off on purpose, and the border router starts its network when it starts.
            if (!createdNetwork.TryMatch(dataset))
            {
                return (state, "Thread is turned off on the border router, although it has a network. Restart the border router to turn it on.");
            }

            return await EnableAsync(client, createdNetwork, cancellationToken);
        }
        catch (ThreadBorderRouterException exception)
        {
            return (null, exception.Message);
        }
    }

    /// <summary>Turns on the network HomeBlaze created; while that fails, the state stays the one read before, off.</summary>
    private static async Task<(ThreadBorderRouterState? State, string? Problem)> EnableAsync(
        ThreadBorderRouterClient client, ThreadCreatedNetwork createdNetwork, CancellationToken cancellationToken)
    {
        try
        {
            await client.EnableAsync(cancellationToken);
            var state = await client.GetStateAsync(cancellationToken);
            if (state != ThreadBorderRouterState.Disabled)
            {
                createdNetwork.Forget();
            }

            return (state, null);
        }
        catch (ThreadBorderRouterException exception)
        {
            return (ThreadBorderRouterState.Disabled, exception.Message);
        }
    }

    /// <summary>
    /// Creates a network when the server has none. Between the server's answer and the border router's write, another
    /// client can still give the server one, or the connection can be lost without being noticed yet.
    /// </summary>
    private async Task<(ThreadDataset? Dataset, string? Problem)> CreateNetworkAsync(ThreadBorderRouterClient client, CancellationToken cancellationToken)
    {
        // 0xFFFF is the broadcast PAN ID; the upper bound is exclusive.
        var panId = (ushort)RandomNumberGenerator.GetInt32(0, 0xFFFF);
        var networkName = string.Create(CultureInfo.InvariantCulture, $"HomeBlaze-{panId:X4}");

        // The last step before the write. A connection that ends from here on cancels the token, which also prevents a
        // write that has not started.
        var (canCreate, problem) = await _datasetSync.CheckHasNoNetworkAsync(cancellationToken);
        if (!canCreate)
        {
            return (null, problem);
        }

        // A save that changed a URL ends the connection at once, while the token follows only through a callback.
        if (IsEnded(cancellationToken))
        {
            throw new OperationCanceledException(cancellationToken);
        }

        // Before the write, so that a lost answer or a canceled check still remembers the network.
        var createdNetwork = _coordinator.CreatedNetwork;
        createdNetwork.OnCreating(panId);
        var isCreated = await client.TryCreateNetworkAsync(networkName, panId, DefaultChannel, cancellationToken);
        if (!isCreated)
        {
            createdNetwork.Forget();
        }

        var dataset = await client.GetActiveDatasetAsync(cancellationToken);
        if (dataset is not null)
        {
            if (isCreated)
            {
                _logger.LogInformation("Created the Thread network {NetworkName} on the border router.", dataset.NetworkName);
            }

            return (dataset, null);
        }

        return (null, isCreated
            ? "The border router accepted a new Thread network but reports none. Restart the border router."
            : "The border router did not accept a new Thread network, because Thread is turned on without one. Restart the border router.");
    }

    /// <summary>Gets the firmware version. A failure does not keep the check from showing the rest.</summary>
    private static async Task<(string? Firmware, string? Problem)> GetFirmwareAsync(
        ThreadBorderRouterClient client, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.GetFirmwareAsync(cancellationToken), null);
        }
        catch (ThreadBorderRouterException exception)
        {
            return (null, exception.Message);
        }
    }

    private bool IsEnded(CancellationToken cancellationToken) => _connectionToken.IsCancellationRequested || cancellationToken.IsCancellationRequested;

    private void ShowProblem(string problem)
    {
        _coordinator.Apply(this, null, null, null, problem);
        LogProblem(problem);
    }

    /// <summary>Logs a new problem once, not on every check; a check without one forgets it.</summary>
    private void LogProblem(string? problem)
    {
        if (problem is not null && problem != _loggedProblem)
        {
            _logger.LogWarning("{Problem}", problem);
        }

        _loggedProblem = problem;
    }

    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(CheckInterval, _timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await _checkRequests.Reader.ReadAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            // The interval passed, or the connection ended: the loop checks the token.
        }
    }
}
