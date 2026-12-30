using System.Globalization;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Pans, tilts and zooms what a stream of a camera shows, for one configuration. The camera is asked how to move it by the
/// first call, and again after an attempt that failed. Fails as <see cref="ICameraMovementController"/> describes.
/// </summary>
internal sealed class OnvifMovement
{
    // Held from before a request until its answer, because the camera could handle a request on another connection first. It
    // also guards the client, which is not thread-safe. Only the reading of the target uses the client without a turn, which
    // is safe because nothing is sent before a reading succeeded, and none follows then.
    private readonly SemaphoreSlim _turn = new(1);
    private readonly Lock _targetLock = new();
    private readonly RtspConnectionOptions _options;
    private readonly OnvifClient? _client; // Null without a valid port
    private readonly CancellationToken _stopping;
    private Task<Target>? _target;
    private int _latestCommand;

    /// <param name="options">The stream, whose host is contacted, and the login.</param>
    /// <param name="port">The port of ONVIF. Nothing can move when it is null or not from 1 to 65535.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="stopping">Ends all requests.</param>
    public OnvifMovement(RtspConnectionOptions options, int? port, TimeProvider timeProvider, CancellationToken stopping)
    {
        _options = options;
        _stopping = stopping;
        if (port is >= 1 and <= 65535)
        {
            var deviceAddress = OnvifClient.CreateDeviceAddress(options.Url.Host, port.Value);
            _client = new OnvifClient(deviceAddress, options.Username, options.Password, timeProvider);
        }
    }

    public async Task<CameraMovementCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken)
    {
        var target = await GetTargetAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return target.Capabilities;
    }

    public async Task MoveAsync(double pan, double tilt, double zoom, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pan, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pan, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(tilt, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tilt, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(zoom, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(zoom, 1);
        cancellationToken.ThrowIfCancellationRequested();

        var command = Interlocked.Increment(ref _latestCommand);
        try
        {
            await Start(target => SendMoveAsync(target, command, pan, tilt, zoom, cancellationToken)).WaitAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested(); // The move can end without being sent before the wait is canceled
        }
        catch (OperationCanceledException)
        {
            // Aborting the request would not help, because the camera may already have received it. A later command replaces
            // this move anyway and must not be stopped, which is only certain when it is the turn of the stop.
            _ = Start(target => IsLatest(command) ? SendStopAsync(target) : Task.CompletedTask);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _latestCommand); // Drops every move that is not sent yet
        return Start(SendStopAsync).WaitAsync(cancellationToken);
    }

    /// <summary>Sends when it is its turn, also when the caller does not wait for it anymore.</summary>
    private Task Start(Func<Target, Task> sendAsync)
    {
        var running = RunAsync(GetTargetAsync(), sendAsync);
        ImageCapture.ObserveFailure(running);
        return running;
    }

    private async Task RunAsync(Task<Target> target, Func<Target, Task> sendAsync)
    {
        try
        {
            await _turn.WaitAsync(_stopping).ConfigureAwait(false);
            try
            {
                await sendAsync(await target.ConfigureAwait(false)).ConfigureAwait(false);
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

    private bool IsLatest(int command) => command == Volatile.Read(ref _latestCommand);

    private async Task SendMoveAsync(
        Target target, int command, double pan, double tilt, double zoom, CancellationToken cancellationToken)
    {
        var (client, address, token) = GetProfile(target);
        var (canPanAndTilt, canZoom) = (target.Capabilities.CanPanAndTilt, target.Capabilities.CanZoom);
        if (!canPanAndTilt && (pan != 0 || tilt != 0))
        {
            throw new InvalidOperationException("The camera cannot pan or tilt.");
        }

        if (!canZoom && zoom != 0)
        {
            throw new InvalidOperationException("The camera cannot zoom.");
        }

        // The token only keeps the move from being sent and does not abort it.
        if (cancellationToken.IsCancellationRequested || !IsLatest(command))
        {
            return;
        }

        // A speed that is left out would go on, so everything that can move is named.
        var panAndTilt = string.Create(CultureInfo.InvariantCulture, $"""<PanTilt x="{pan}" y="{tilt}" xmlns="http://www.onvif.org/ver10/schema"/>""");
        var zooming = string.Create(CultureInfo.InvariantCulture, $"""<Zoom x="{zoom}" xmlns="http://www.onvif.org/ver10/schema"/>""");
        var request = XElement.Parse(
            $"""
             <ContinuousMove xmlns="http://www.onvif.org/ver20/ptz/wsdl">
             <ProfileToken>{new XText(token)}</ProfileToken>
             <Velocity>{(canPanAndTilt ? panAndTilt : "")}{(canZoom ? zooming : "")}</Velocity>
             <Timeout>PT2S</Timeout>
             </ContinuousMove>
             """);
        await client.SendAsync(address, request, _stopping).ConfigureAwait(false);
    }

    private Task SendStopAsync(Target target)
    {
        var (client, address, token) = GetProfile(target);
        var request = XElement.Parse(
            $"""
             <Stop xmlns="http://www.onvif.org/ver20/ptz/wsdl">
             <ProfileToken>{new XText(token)}</ProfileToken>
             <PanTilt>{(target.Capabilities.CanPanAndTilt ? "true" : "false")}</PanTilt>
             <Zoom>{(target.Capabilities.CanZoom ? "true" : "false")}</Zoom>
             </Stop>
             """);
        return client.SendAsync(address, request, _stopping);
    }

    private (OnvifClient Client, Uri Address, string Token) GetProfile(Target target) => target.Profile ?? throw new InvalidOperationException(
        _client is null ? "The camera has no valid ONVIF port." : "The camera offers no pan, tilt or zoom over ONVIF.");

    /// <summary>
    /// Returns how the camera is moved. Calls that overlap share one reading and its failure, so that they do not send one
    /// wrong login each. A later call reads again.
    /// </summary>
    private Task<Target> GetTargetAsync()
    {
        lock (_targetLock)
        {
            if (_target is null or { IsFaulted: true })
            {
                _target = StartReadingAsync();
                ImageCapture.ObserveFailure(_target);
            }

            return _target;
        }
    }

    private async Task<Target> StartReadingAsync()
    {
        try
        {
            return await ReadTargetAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            throw CreateStoppedException(exception);
        }
    }

    private async Task<Target> ReadTargetAsync()
    {
        if (_client is not null)
        {
            var (mediaAddress, movementAddress) = await _client.GetServiceAddressesAsync(_stopping).ConfigureAwait(false);
            if (movementAddress is not null &&
                await FindProfileAsync(_client, mediaAddress).ConfigureAwait(false) is { Movement: { } capabilities } profile)
            {
                return new Target((_client, movementAddress, profile.Token), capabilities);
            }
        }

        return new Target(null, new CameraMovementCapabilities());
    }

    /// <summary>Returns the first profile that moves what the stream shows, or null when none does.</summary>
    private async Task<OnvifMediaProfile?> FindProfileAsync(OnvifClient client, Uri mediaAddress)
    {
        var profiles = await client.GetProfilesAsync(mediaAddress, _stopping).ConfigureAwait(false);
        var movable = profiles.Where(profile => profile.Movement is not null).ToArray();
        if (movable.Length == 0 || profiles.Select(profile => profile.VideoSource).OfType<string>().Distinct().Count() < 2)
        {
            return movable.FirstOrDefault();
        }

        // A camera with several lenses, or a recorder, where another profile could move something else.
        profiles = await client.AddStreamUrlsAsync(mediaAddress, profiles, _stopping).ConfigureAwait(false);
        var shown = profiles.FirstOrDefault(profile => profile.StreamUrl is { } url && IsShown(url)) ?? throw client.CreateException(
            "has several video sources and does not name the configured stream address, so it is not known what to move.");
        return shown.Movement is not null ? shown : movable.FirstOrDefault(profile => profile.VideoSource == shown.VideoSource);
    }

    private bool IsShown(Uri streamUrl) =>
        (_options with { Url = streamUrl }).Port == _options.Port && streamUrl.PathAndQuery == _options.Url.PathAndQuery;

    /// <param name="Profile">What is sent to move the camera, or null when nothing can move.</param>
    /// <param name="Capabilities">What can move.</param>
    private sealed record Target((OnvifClient Client, Uri Address, string Token)? Profile, CameraMovementCapabilities Capabilities);
}
