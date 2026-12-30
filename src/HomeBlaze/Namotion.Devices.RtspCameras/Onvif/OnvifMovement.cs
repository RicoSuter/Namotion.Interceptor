using System.Globalization;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Pans, tilts and zooms what a stream of a camera shows and reads its position, for one configuration. The camera is asked how
/// to move it by the first call or reading, and again after an attempt that failed. A refused login is repeated as a failure
/// for one minute, without a request, but one that is refused for the position keeps only further readings from being sent. Fails
/// as <see cref="ICameraMovementController"/> and <see cref="ICameraPositionController"/> describe.
/// </summary>
internal sealed class OnvifMovement
{
    private static readonly TimeSpan ReadingTimeout = TimeSpan.FromSeconds(30);

    // Held from before a request until its answer, because the camera could handle a request on another connection first. It
    // also guards the client, which is not thread-safe, and the refused logins. Only the reading of the target uses them without
    // a turn, which is safe because nothing is sent before a reading succeeded, and none follows then.
    private readonly SemaphoreSlim _turn = new(1);
    private readonly Lock _targetLock = new();
    private readonly RtspConnectionOptions _options;
    private readonly OnvifClient? _client; // Null without a valid port
    private readonly TimeProvider _timeProvider;
    private readonly CancellationToken _stopping;
    private (CameraException Failure, long At)? _refusedLogin;
    private (CameraException Failure, long At)? _refusedPositionLogin; // Apart, so that the camera can still be stopped
    private Task<OnvifMovementTarget>? _target;
    private PositionReader? _positionReader;
    private int _latestCommand;

    /// <param name="options">The stream, whose host is contacted, and the login.</param>
    /// <param name="port">The port of ONVIF. Nothing can move when it is null or not from 1 to 65535.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="stopping">Ends all requests.</param>
    public OnvifMovement(RtspConnectionOptions options, int? port, TimeProvider timeProvider, CancellationToken stopping)
    {
        _options = options;
        _timeProvider = timeProvider;
        _stopping = stopping;
        _client = OnvifClient.Create(options, port, timeProvider);
    }

    /// <summary>
    /// Reads the position now, when the capabilities are asked for and after every command. Does nothing without a valid port. Has
    /// to be called before any other method.
    /// </summary>
    /// <param name="logger">Gets the problems.</param>
    /// <param name="onChanged">Called as described for <see cref="PositionReader"/>.</param>
    public void StartPositionReader(ILogger logger, Action<OnvifPosition> onChanged)
    {
        if (_client is not null)
        {
            _positionReader = new PositionReader(ReadPositionAsync, _timeProvider, logger, onChanged, _stopping);
            _positionReader.ReadOnce();
        }
    }

    public async Task<CameraMovementCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        var target = await GetTargetAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        _positionReader?.ReadOnce();
        return target.Capabilities;
    }

    public async Task MoveAsync(decimal pan, decimal tilt, decimal zoom, CancellationToken cancellationToken)
    {
        ThrowIfOutOfRange(pan, "Pan");
        ThrowIfOutOfRange(tilt, "Tilt");
        ThrowIfOutOfRange(zoom, "Zoom");

        await StartMoveAsync((target, token) => CreateMove(target, token, pan, tilt, zoom), cancellationToken).ConfigureAwait(false);
    }

    public async Task MoveToPositionAsync(decimal? pan, decimal? tilt, decimal? zoom, CancellationToken cancellationToken)
    {
        ThrowIfOutOfRange(pan, -1);
        ThrowIfOutOfRange(tilt, -1);
        ThrowIfOutOfRange(zoom, 0);
        if (pan is null != tilt is null)
        {
            throw new ArgumentException("The camera moves pan and tilt only together, so give both or none.");
        }

        if (pan is null && zoom is null)
        {
            throw new ArgumentException("No position is given.");
        }

        var position = new OnvifPosition(pan, tilt, zoom);
        await StartMoveAsync((target, token) => CreateMoveToPosition(target, token, position), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a command that moves the camera, and stops the camera when the caller leaves before it is answered.</summary>
    private async Task StartMoveAsync(Func<OnvifMovementTarget, string, XElement> createRequest, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var command = Interlocked.Increment(ref _latestCommand);
        try
        {
            await Start(command, createRequest, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested(); // The move can end without being sent before the wait is canceled
        }
        catch (OperationCanceledException)
        {
            // Aborting the request would not help, because the camera may already have received it. The stop has the number of
            // the move, so that it does not end a later one.
            _ = Start(command, CreateStop, CancellationToken.None);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        var command = Interlocked.Increment(ref _latestCommand);
        return Start(command, CreateStop, CancellationToken.None).WaitAsync(cancellationToken);
    }

    // For a user, who enters percent: names neither the value, which is from -1 to 1, nor the parameter, which .NET would add.
    private static void ThrowIfOutOfRange(decimal value, string name)
    {
        if (value is < -1 or > 1)
        {
            throw new ArgumentOutOfRangeException($"{name} must be from -100 % to 100 %.", innerException: null);
        }
    }

    private static void ThrowIfOutOfRange(decimal? position, decimal minimum, [CallerArgumentExpression(nameof(position))] string? name = null)
    {
        if (position < minimum || position > 1)
        {
            throw new ArgumentOutOfRangeException(name, position, $"The position has to be from {minimum} to 1.");
        }
    }

    /// <summary>Sends when it is its turn, also when the caller does not wait for it anymore.</summary>
    /// <param name="command">The number of the command. A later one replaces every command that is not sent yet.</param>
    /// <param name="createRequest">
    /// Creates the request from the target and the token of its profile. Throws when the camera cannot do it.
    /// </param>
    /// <param name="cancellationToken">Only keeps the command from being sent, and does not abort it.</param>
    private Task Start(int command, Func<OnvifMovementTarget, string, XElement> createRequest, CancellationToken cancellationToken)
    {
        var running = RunAsync(GetTargetAsync(), command, createRequest, cancellationToken);
        running.ObserveFailure();
        _positionReader?.ReadUntilUnchanged(running);
        return running;
    }

    private async Task RunAsync(
        Task<OnvifMovementTarget> reading, int command, Func<OnvifMovementTarget, string, XElement> createRequest, CancellationToken cancellationToken)
    {
        try
        {
            await _turn.WaitAsync(_stopping).ConfigureAwait(false);
            try
            {
                var target = await reading.ConfigureAwait(false);
                var (client, address, token) = target.Profile ?? throw new InvalidOperationException(
                    _client is null ? OnvifClient.InvalidPortMessage : "The camera offers no pan, tilt or zoom over ONVIF.");
                var request = createRequest(target, token);
                if (!cancellationToken.IsCancellationRequested && command == Volatile.Read(ref _latestCommand))
                {
                    await AskAsync(() => client.SendAsync(address, request, _stopping)).ConfigureAwait(false);
                }
            }
            finally
            {
                _turn.Release();
            }
        }
        catch (OperationCanceledException exception)
        {
            throw CreateStoppedException(exception);
        }
    }

    private static InvalidOperationException CreateStoppedException(OperationCanceledException exception) =>
        new("The camera was stopped or its settings were changed.", exception);

    private static XElement CreateMove(OnvifMovementTarget target, string token, decimal pan, decimal tilt, decimal zoom)
    {
        var capabilities = target.Capabilities;
        ThrowIfNotSupported(capabilities.CanPan, pan, "pan");
        ThrowIfNotSupported(capabilities.CanTilt, tilt, "tilt");
        ThrowIfNotSupported(capabilities.CanZoom, zoom, "zoom");

        // A speed that is left out would go on, so everything that can move is named.
        var panAndTilt = string.Create(CultureInfo.InvariantCulture, $"""<PanTilt x="{pan}" y="{tilt}" xmlns="http://www.onvif.org/ver10/schema"/>""");
        var zooming = string.Create(CultureInfo.InvariantCulture, $"""<Zoom x="{zoom}" xmlns="http://www.onvif.org/ver10/schema"/>""");
        return XElement.Parse(
            $"""
             <ContinuousMove xmlns="http://www.onvif.org/ver20/ptz/wsdl">
             <ProfileToken>{new XText(token)}</ProfileToken>
             <Velocity>{(CanPanOrTilt(capabilities) ? panAndTilt : "")}{(capabilities.CanZoom ? zooming : "")}</Velocity>
             <Timeout>PT2S</Timeout>
             </ContinuousMove>
             """);
    }

    private static XElement CreateMoveToPosition(OnvifMovementTarget target, string token, OnvifPosition position)
    {
        if (!target.CanPanAndTiltToPosition && (position.Pan is not null || !target.CanZoomToPosition))
        {
            throw new InvalidOperationException("The camera cannot move to a position over ONVIF.");
        }

        if (!target.CanZoomToPosition && position.Zoom is not null)
        {
            throw new InvalidOperationException("The camera cannot zoom to a position over ONVIF.");
        }

        return XElement.Parse(
            $"""
             <AbsoluteMove xmlns="http://www.onvif.org/ver20/ptz/wsdl">
             <ProfileToken>{new XText(token)}</ProfileToken>
             <Position>{position.ToXml()}</Position>
             </AbsoluteMove>
             """);
    }

    private static XElement CreateStop(OnvifMovementTarget target, string token) =>
        XElement.Parse(
            $"""
             <Stop xmlns="http://www.onvif.org/ver20/ptz/wsdl">
             <ProfileToken>{new XText(token)}</ProfileToken>
             <PanTilt>{(CanPanOrTilt(target.Capabilities) ? "true" : "false")}</PanTilt>
             <Zoom>{(target.Capabilities.CanZoom ? "true" : "false")}</Zoom>
             </Stop>
             """);

    /// <summary>Asks for the position, which is no command and replaces none. Returns no values for a camera that cannot move.</summary>
    private async Task<OnvifPosition> ReadPositionAsync(CancellationToken cancellationToken)
    {
        var target = await GetTargetAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (target.Profile is not var (client, address, token))
        {
            return new OnvifPosition();
        }

        var request = XElement.Parse($"""<GetStatus xmlns="http://www.onvif.org/ver20/ptz/wsdl"><ProfileToken>{new XText(token)}</ProfileToken></GetStatus>""");
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfRefused(_refusedLogin);
            ThrowIfRefused(_refusedPositionLogin);

            // Can be aborted at any time, because it changes nothing.
            return OnvifPosition.Read(await client.SendAsync(address, request, cancellationToken).ConfigureAwait(false));
        }
        catch (CameraException exception) when (exception.IsLoginRefused)
        {
            _refusedPositionLogin = (exception, _timeProvider.GetTimestamp());
            throw;
        }
        finally
        {
            _turn.Release();
        }
    }

    private static void ThrowIfNotSupported(bool isSupported, decimal speed, string movement)
    {
        if (!isSupported && speed != 0)
        {
            throw new InvalidOperationException($"The camera cannot {movement}.");
        }
    }

    /// <summary>ONVIF moves both with one element.</summary>
    private static bool CanPanOrTilt(CameraMovementCapabilities capabilities) => capabilities.CanPan || capabilities.CanTilt;

    /// <summary>Asks the camera, or repeats the failure without asking when it refused the login less than a minute ago.</summary>
    private async Task<T> AskAsync<T>(Func<Task<T>> askAsync)
    {
        ThrowIfRefused(_refusedLogin);
        try
        {
            return await askAsync().ConfigureAwait(false);
        }
        catch (CameraException exception) when (exception.IsLoginRefused)
        {
            _refusedLogin = (exception, _timeProvider.GetTimestamp());
            throw;
        }
    }

    private void ThrowIfRefused((CameraException Failure, long At)? refusedLogin)
    {
        if (refusedLogin is var (failure, refusedAt) && _timeProvider.GetElapsedTime(refusedAt) < RetryDelays.RefusedLogin)
        {
            throw new CameraException(failure.Message, failure);
        }
    }

    /// <summary>
    /// Returns how the camera is moved. Calls that overlap share one reading and its failure. A later call reads again, except
    /// when another attempt is of no use.
    /// </summary>
    private Task<OnvifMovementTarget> GetTargetAsync()
    {
        lock (_targetLock)
        {
            if (_target is null or { IsFaulted: true, Exception.InnerException: not InvalidOperationException })
            {
                _target = StartReadingAsync();
                _target.ObserveFailure();
            }

            return _target;
        }
    }

    private async Task<OnvifMovementTarget> StartReadingAsync()
    {
        if (_client is null)
        {
            return OnvifMovementTarget.Nothing;
        }

        using var timeout = new CancellationTokenSource(ReadingTimeout, _timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping, timeout.Token);
        try
        {
            return await AskAsync(() => OnvifMovementTarget.ReadAsync(_client, _options, cancellation.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            throw _stopping.IsCancellationRequested ? CreateStoppedException(exception) : _client.CreateException("did not answer.", exception);
        }
    }
}
