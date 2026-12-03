using System.Globalization;
using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter;

/// <summary>
/// Checks the Thread border router of a <see cref="MatterController"/>: shows its state, creates its network when
/// neither it nor the Matter server has one, and passes its dataset to the Matter server. It writes to the border
/// router only to create that network and to turn it on once. Each check uses one <see cref="MatterSession"/>.
/// </summary>
internal sealed class ThreadBorderRouterMonitor(MatterController controller, ILogger logger)
{
    /// <summary>How long to wait between two checks, also after a failed one.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    // The channel Home Assistant uses too, between the common Wi-Fi channels 1, 6 and 11.
    private const int DefaultChannel = 15;

    // Holds at most one request, so requests during a check lead to one further check.
    private readonly Channel<bool> _checkRequests = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly ThreadDatasetSync _datasetSync = new(logger);

    // The URL that everything below belongs to, as well as what the controller shows. Used only by the loop.
    private string? _url;

    // The network whose creation was sent but which is not known to be turned on. Set before the request, because a
    // request without an answer can have created the network. Only the name tells whether it did, not the answer: one
    // that says there is a network already can be the answer to a repeated request.
    private string? _createdNetworkName;

    private string? _loggedProblem;

    /// <summary>Gets or sets the clock of the check interval and the request timeout; set it before the controller starts.</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>
    /// Asks for a check now, because the Matter server is connected or the session was replaced. Call it after the
    /// change, so that the check sees it.
    /// </summary>
    public void RequestCheck() => _checkRequests.Writer.TryWrite(true);

    /// <summary>Gets the ID of the Thread entry that was passed to the server of this connection, or null for none.</summary>
    public string? GetDatasetId(IMatterController connection) => _datasetSync.GetEntryId(connection);

    /// <summary>
    /// Checks on every request and every <see cref="CheckInterval"/> until the token is canceled. An unexpected error is
    /// logged and ends only the check, never the loop.
    /// </summary>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var session = controller.Session;
            try
            {
                if (session.ThreadBorderRouterUrl != _url)
                {
                    _createdNetworkName = null;
                    _loggedProblem = null;
                    _datasetSync.Reset();
                    controller.ApplyThreadBorderRouter(null, null, null, null, null);

                    // Only now, so that a clear that failed is tried again.
                    _url = session.ThreadBorderRouterUrl;
                }

                if (_url is not null)
                {
                    await RunCheckAsync(session, _url, stoppingToken);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                ReportUnexpected(exception);
            }

            await WaitAsync(_url is null && session.ThreadBorderRouterUrl is null ? Timeout.InfiniteTimeSpan : CheckInterval, stoppingToken);
        }

        try
        {
            controller.ApplyThreadBorderRouter(null, null, null, null, null);
        }
        catch (Exception exception)
        {
            ReportUnexpected(exception);
        }
    }

    private async Task RunCheckAsync(MatterSession session, string url, CancellationToken stoppingToken)
    {
        using var checkCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, session.Replaced);
        try
        {
            await CheckAsync(session, url, checkCancellation.Token);
        }
        catch (Exception) when (checkCancellation.IsCancellationRequested)
        {
            // Stopping, or the session was replaced, which also requested a check. Whatever this check found is outdated.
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

    private async Task CheckAsync(MatterSession session, string urlText, CancellationToken cancellationToken)
    {
        var url = ThreadBorderRouterUrl.TryParse(urlText) ?? throw new ThreadBorderRouterException(
            "The URL of the Thread border router is not valid. Enter a unix:///path, http://host:port or https://host URL.");

        using var client = new ThreadBorderRouterClient(url, TimeProvider);
        var serverResult = ThreadServerResult.Done;
        var dataset = await client.GetActiveDatasetAsync(cancellationToken);
        if (dataset is null)
        {
            (dataset, serverResult) = await CreateNetworkAsync(client, session, cancellationToken);
        }

        var (state, stateProblem) = await EnsureEnabledAsync(client, dataset, cancellationToken);
        if (dataset is not null)
        {
            serverResult = await _datasetSync.SendAsync(session, dataset, cancellationToken);
        }

        var (firmware, firmwareProblem) = await GetFirmwareAsync(client, cancellationToken);

        // Nothing of a check that was canceled by now may be shown.
        cancellationToken.ThrowIfCancellationRequested();
        var problem = serverResult.Problem ?? stateProblem ?? firmwareProblem;
        var datasetId = session.Connection is { } connection ? _datasetSync.GetEntryId(connection) : null;
        controller.ApplyThreadBorderRouter(state, dataset?.NetworkName, firmware, problem, datasetId);

        // Without the server, the check cannot tell whether an earlier problem is solved.
        if (problem is not null || serverResult.IsDone)
        {
            LogProblem(problem);
        }
    }

    /// <summary>Gets the state, after turning Thread on when this controller created the network.</summary>
    private async Task<(ThreadBorderRouterState State, string? Problem)> EnsureEnabledAsync(
        ThreadBorderRouterClient client, ThreadDataset? dataset, CancellationToken cancellationToken)
    {
        var state = await client.GetStateAsync(cancellationToken);
        if (state != ThreadBorderRouterState.Disabled)
        {
            _createdNetworkName = null;
            return (state, null);
        }

        if (dataset is null)
        {
            return (state, null);
        }

        // Any other network may have been turned off on purpose.
        if (dataset.NetworkName != _createdNetworkName)
        {
            return (state, "Thread is turned off on the border router, although it has a network. Restart the border router to turn it on.");
        }

        await client.EnableAsync(cancellationToken);
        _createdNetworkName = null;
        return (await client.GetStateAsync(cancellationToken), null);
    }

    /// <summary>
    /// Creates a network when the server has none. Between the server's answer and the border router's write, another
    /// client can still give the server one, or the connection can be lost without being noticed yet.
    /// </summary>
    private async Task<(ThreadDataset? Dataset, ThreadServerResult Result)> CreateNetworkAsync(
        ThreadBorderRouterClient client, MatterSession session, CancellationToken cancellationToken)
    {
        // 0xFFFF is the broadcast PAN ID; the upper bound is exclusive.
        var panId = (ushort)RandomNumberGenerator.GetInt32(0, 0xFFFF);
        var networkName = string.Create(CultureInfo.InvariantCulture, $"HomeBlaze-{panId:X4}");

        // The last step before the write. A session that is replaced from here on cancels the token, which also
        // prevents a write that has not started.
        var result = await ThreadDatasetSync.CheckHasNoNetworkAsync(session, cancellationToken);
        if (!result.IsDone)
        {
            return (null, result);
        }

        _createdNetworkName = networkName;
        if (await client.TryCreateNetworkAsync(networkName, panId, DefaultChannel, cancellationToken))
        {
            logger.LogInformation("Created the Thread network {NetworkName} on the border router.", networkName);
        }

        var dataset = await client.GetActiveDatasetAsync(cancellationToken);
        return (dataset, dataset is not null
            ? result
            : ThreadServerResult.Failed(
                "The border router did not accept a new Thread network, because Thread is turned on without one. Restart the border router."));
    }

    /// <summary>Gets the firmware version. A failure does not keep the check from passing the dataset on.</summary>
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

    private void ShowProblem(string problem)
    {
        controller.ApplyThreadBorderRouter(null, null, null, problem, null);
        LogProblem(problem);
    }

    /// <summary>Logs an unexpected error with its type only, because its message could quote the dataset.</summary>
    private void ReportUnexpected(Exception exception)
    {
        try
        {
            LogProblem($"The Thread border router could not be checked ({exception.GetType().Name}).");
        }
        catch (Exception)
        {
            // Reporting must not end the loop either; the next check reports again.
        }
    }

    private void LogProblem(string? problem)
    {
        // Each problem once, not on every check.
        if (problem == _loggedProblem)
        {
            return;
        }

        if (problem is not null)
        {
            logger.LogWarning("{Problem}", problem);
        }
        else
        {
            logger.LogInformation("The Thread border router works again.");
        }

        _loggedProblem = problem;
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        using var timeout = new CancellationTokenSource(delay, TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
        try
        {
            await _checkRequests.Reader.ReadAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            // The delay passed, or stopping: the loop checks the token.
        }
    }
}
