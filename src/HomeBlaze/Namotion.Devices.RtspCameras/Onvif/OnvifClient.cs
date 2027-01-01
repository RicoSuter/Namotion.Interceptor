using System.Globalization;
using System.Net;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Asks a camera over ONVIF. Every failure is a <see cref="CameraException"/> with a message for the user, which names only
/// the host and the port of <paramref name="deviceAddress"/>. That is also the only host that is contacted: of the addresses
/// that the camera names, only the port, the path and the query are used. Not thread-safe.
/// </summary>
/// <param name="deviceAddress">The address of the device service, over http.</param>
/// <param name="username">Null or empty for a camera without a login.</param>
/// <param name="password">The password of the user, which is only sent as a digest.</param>
/// <param name="timeProvider">The clock that measures how long an answer takes.</param>
internal sealed class OnvifClient(Uri deviceAddress, string? username, string? password, TimeProvider timeProvider)
{
    public const string InvalidPortMessage = "The camera has no valid ONVIF port.";
    public const string Unreadable = "sent data that cannot be read.";

    /// <summary>How long an answer may take, in addition to the time that the camera is asked to wait.</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    private const int MaximumAnswerBytes = 256 * 1024;

    private const int MaximumYear = 2100; // A clock that was never set is in the past

    // The time of a camera has whole seconds and takes a moment to arrive.
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(5);

    // Keeps no connection and no cookie, so all cameras can share it. A redirect or a proxy could pass the login to another host.
    private static readonly HttpClient HttpClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.Zero // A camera can close a kept connection just when a request is sent
    })
    {
        MaxResponseContentBufferSize = MaximumAnswerBytes,
        Timeout = Timeout.InfiniteTimeSpan // Each answer has its own limit
    };

    private TimeSpan? _clockOffset;

    /// <summary>Creates a client for the host and the login of a stream, or returns null when the port is not from 1 to 65535.</summary>
    public static OnvifClient? Create(RtspConnectionOptions options, int? port, TimeProvider timeProvider) =>
        port is >= 1 and <= 65535
            ? new OnvifClient(CreateDeviceAddress(options.Url.Host, port.Value), options.Username, options.Password, timeProvider)
            : null;

    /// <summary>Returns the address of the device service on a host. An IPv6 address is in brackets.</summary>
    public static Uri CreateDeviceAddress(string host, int port) => new UriBuilder("http", host, port, "/onvif/device_service").Uri;

    /// <summary>Reads how the camera offers its video, in the order of the camera.</summary>
    public async Task<OnvifMediaProfile[]> GetMediaProfilesAsync(CancellationToken cancellationToken)
    {
        var capabilities = await GetCapabilitiesAsync("Media", cancellationToken).ConfigureAwait(false);
        var mediaAddress = ReadMediaAddress(capabilities);
        var profiles = await GetProfilesAsync(mediaAddress, cancellationToken).ConfigureAwait(false);
        for (var index = 0; index < profiles.Length; index++)
        {
            if (profiles[index].IsH264)
            {
                var streamUrl = await GetStreamUrlAsync(mediaAddress, profiles[index].Token, cancellationToken).ConfigureAwait(false);
                profiles[index] = profiles[index] with { StreamUrl = streamUrl };
            }
        }

        return profiles;
    }

    /// <summary>Reads the addresses of the services for video and for movement, which is null when the camera has none.</summary>
    public async Task<(Uri Media, Uri? Movement)> GetServiceAddressesAsync(CancellationToken cancellationToken)
    {
        var capabilities = await GetCapabilitiesAsync("All", cancellationToken).ConfigureAwait(false);
        return (ReadMediaAddress(capabilities), ReadServiceAddress(capabilities, "PTZ"));
    }

    /// <summary>Reads the address of the service for events, which is null when the camera has none.</summary>
    public async Task<Uri?> GetEventsAddressAsync(CancellationToken cancellationToken) =>
        ReadServiceAddress(await GetCapabilitiesAsync("All", cancellationToken).ConfigureAwait(false), "Events");

    /// <summary>Reads the profiles without the addresses of their streams, in the order of the camera.</summary>
    public async Task<OnvifMediaProfile[]> GetProfilesAsync(Uri mediaAddress, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(
            mediaAddress, XElement.Parse("""<GetProfiles xmlns="http://www.onvif.org/ver10/media/wsdl"/>"""), cancellationToken).ConfigureAwait(false);
        return [.. answer.Elements().Where(element => element.Name.LocalName == "Profiles").Select(ReadProfile)];
    }

    /// <summary>Reads the address of the stream of a profile, on the host of the device service.</summary>
    public async Task<Uri> GetStreamUrlAsync(Uri mediaAddress, string token, CancellationToken cancellationToken)
    {
        var request = XElement.Parse(
            $"""
             <GetStreamUri xmlns="http://www.onvif.org/ver10/media/wsdl">
             <StreamSetup>
             <Stream xmlns="http://www.onvif.org/ver10/schema">RTP-Unicast</Stream>
             <Transport xmlns="http://www.onvif.org/ver10/schema"><Protocol>RTSP</Protocol></Transport>
             </StreamSetup>
             <ProfileToken>{new XText(token)}</ProfileToken>
             </GetStreamUri>
             """);
        var answer = await SendAsync(mediaAddress, request, cancellationToken).ConfigureAwait(false);
        var streamUrl = MoveToHost(OnvifMessage.Find(answer, "MediaUri", "Uri")?.Value, "rtsp");
        return streamUrl.AbsoluteUri.Length <= RtspConnectionOptions.MaximumEchoedLength && StreamAddress.TryParse(streamUrl.AbsoluteUri, out _, out _)
            ? streamUrl
            : throw CreateUnusableAddressException();
    }

    /// <summary>Sends the element to a service, see <see cref="SendAsync(OnvifRequest, CancellationToken)"/>.</summary>
    public Task<XElement> SendAsync(Uri serviceAddress, XElement body, CancellationToken cancellationToken) =>
        SendAsync(new OnvifRequest(serviceAddress, body), cancellationToken);

    /// <summary>
    /// Sends a request with the login, if there is one, and returns the element in the body of the answer. The token ends the
    /// request with an <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<XElement> SendAsync(OnvifRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(username))
        {
            var answer = await ExchangeAsync(request, null, cancellationToken).ConfigureAwait(false);
            return ReadAnswer(answer, request);
        }

        // A camera refuses a login whose time is not its own, and many have a wrong clock.
        var keptOffset = _clockOffset;
        var offset = keptOffset ?? await ReadClockOffsetAsync(cancellationToken).ConfigureAwait(false);
        _clockOffset = offset;
        var result = await ExchangeWithLoginAsync(offset).ConfigureAwait(false);
        if (keptOffset is not null && IsLoginRefused(result))
        {
            // Only a clock that was set since then is a reason to try again, because wrong logins can lock the account.
            offset = await ReadClockOffsetAsync(cancellationToken).ConfigureAwait(false);
            _clockOffset = offset;
            if ((offset - keptOffset.Value).Duration() > ClockTolerance)
            {
                result = await ExchangeWithLoginAsync(offset).ConfigureAwait(false);
            }
        }

        return ReadAnswer(result, request);

        Task<(HttpStatusCode, XElement?)> ExchangeWithLoginAsync(TimeSpan clockOffset) => ExchangeAsync(
            request, OnvifSecurityHeader.Create(username, password, timeProvider.GetUtcNow() + clockOffset), cancellationToken);
    }

    /// <summary>A failure with a message for the user: the camera, followed by the problem as the rest of the sentence.</summary>
    public CameraException CreateException(string problem, Exception? innerException = null) =>
        new(GetMessage(problem), innerException);

    /// <summary>
    /// Returns the address with the host of the device service and without a login, because a camera behind another network
    /// names an address that is not reachable, and a compromised one could name any host.
    /// </summary>
    public Uri MoveToHost(string? address, string scheme) =>
        Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == scheme && url.Host.Length > 0
            ? new UriBuilder(url) { Host = deviceAddress.Host, UserName = "", Password = "", Fragment = "" }.Uri
            : throw CreateUnusableAddressException();

    /// <summary>The message of <see cref="CreateException"/>.</summary>
    public string GetMessage(string problem) => $"The camera at {deviceAddress.Host}:{deviceAddress.Port} {problem}";

    private Task<XElement> GetCapabilitiesAsync(string category, CancellationToken cancellationToken) => SendAsync(
        deviceAddress,
        XElement.Parse($"""<GetCapabilities xmlns="http://www.onvif.org/ver10/device/wsdl"><Category>{category}</Category></GetCapabilities>"""),
        cancellationToken);

    /// <summary>Returns null for a service that the camera does not have.</summary>
    private Uri? ReadServiceAddress(XElement capabilities, string service)
    {
        var address = OnvifMessage.Find(capabilities, "Capabilities", service, "XAddr")?.Value;
        return string.IsNullOrWhiteSpace(address) ? null : MoveToHost(address, "http");
    }

    private Uri ReadMediaAddress(XElement capabilities) =>
        MoveToHost(OnvifMessage.Find(capabilities, "Capabilities", "Media", "XAddr")?.Value, "http");

    /// <summary>
    /// Returns how far the clock of the camera is ahead, or zero when the camera answers anything but a usable time, such
    /// as a refusal without a login.
    /// </summary>
    private async Task<TimeSpan> ReadClockOffsetAsync(CancellationToken cancellationToken)
    {
        var request = XElement.Parse("""<GetSystemDateAndTime xmlns="http://www.onvif.org/ver10/device/wsdl"/>""");
        var (_, answer) = await ExchangeAsync(new OnvifRequest(deviceAddress, request), null, cancellationToken).ConfigureAwait(false);
        var parts = answer?.Descendants().FirstOrDefault(element => element.Name.LocalName == "UTCDateTime")?.Descendants()
            .Where(element => !element.HasElements)
            .ToLookup(element => element.Name.LocalName, element => element.Value);
        var isRead = DateTimeOffset.TryParseExact(
            $"{Part("Year")}-{Part("Month")}-{Part("Day")} {Part("Hour")}:{Part("Minute")}:{Part("Second")}",
            "yyyy-M-d H:m:s", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time);
        return isRead && time.Year <= MaximumYear ? time - timeProvider.GetUtcNow() : TimeSpan.Zero;

        string? Part(string name) => parts?[name].FirstOrDefault();
    }

    /// <summary>Returns whatever the camera answers, without a body when that cannot be read. Throws only when there is no answer.</summary>
    private async Task<(HttpStatusCode Status, XElement? Body)> ExchangeAsync(
        OnvifRequest request, XElement? login, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(request.WaitTime + AnswerTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, request.Address) { Content = OnvifMessage.Create(request, login) };
            using var response = await HttpClient.SendAsync(message, cancellation.Token).ConfigureAwait(false);
            var answer = await response.Content.ReadAsByteArrayAsync(cancellation.Token).ConfigureAwait(false);
            return (response.StatusCode, OnvifMessage.ReadBody(answer));
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw CreateException("did not answer.", exception);
        }
        catch (HttpRequestException exception) when (
            exception.HttpRequestError is HttpRequestError.InvalidResponse or HttpRequestError.ConfigurationLimitExceeded)
        {
            // An answer that is no HTTP, or too large.
            return (HttpStatusCode.OK, null);
        }
        catch (HttpRequestException exception)
        {
            throw CreateException("did not answer.", exception);
        }
    }

    private static bool IsLoginRefused((HttpStatusCode Status, XElement? Body) answer) =>
        answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || OnvifMessage.IsLoginFault(answer.Body);

    private XElement ReadAnswer((HttpStatusCode Status, XElement? Body) answer, OnvifRequest request)
    {
        if (IsLoginRefused(answer))
        {
            throw new CameraException(GetMessage("refused the login.")) { IsLoginRefused = true };
        }

        if (answer.Status != HttpStatusCode.OK)
        {
            throw CreateException($"answered with error {(int)answer.Status}.");
        }

        return answer.Body?.Name.LocalName == request.Body.Name.LocalName + "Response" ? answer.Body : throw CreateException(Unreadable);
    }

    private static OnvifMediaProfile ReadProfile(XElement profile)
    {
        var video = OnvifMessage.Find(profile, "VideoEncoderConfiguration");
        var movement = OnvifMessage.Find(profile, "PTZConfiguration");
        return new OnvifMediaProfile(
            profile.Attribute("token")?.Value ?? "", null,
            ReadSize(OnvifMessage.Find(video, "Resolution", "Width")), ReadSize(OnvifMessage.Find(video, "Resolution", "Height")),
            OnvifMessage.Find(video, "Encoding")?.Value,
            ReadMovement(movement),
            OnvifMessage.Find(profile, "VideoSourceConfiguration", "SourceToken")?.Value,
            HasUnit(movement, "DefaultAbsolutePantTiltPositionSpace"), // Written this way in the standard
            HasUnit(movement, "DefaultAbsoluteZoomPositionSpace"));
    }

    private static CameraMovementCapabilities? ReadMovement(XElement? configuration)
    {
        var canPanAndTilt = HasUnit(configuration, "DefaultContinuousPanTiltVelocitySpace");
        var canZoom = HasUnit(configuration, "DefaultContinuousZoomVelocitySpace");
        return canPanAndTilt || canZoom
            ? new CameraMovementCapabilities { CanPan = canPanAndTilt, CanTilt = canPanAndTilt, CanZoom = canZoom }
            : null;
    }

    /// <summary>
    /// ONVIF requires the default unit of a speed for what can move at one until it is stopped, and the one of a position for what
    /// can move to one, so these units say what can.
    /// </summary>
    private static bool HasUnit(XElement? configuration, string name) =>
        !string.IsNullOrWhiteSpace(OnvifMessage.Find(configuration, name)?.Value);

    private static int ReadSize(XElement? element) =>
        int.TryParse(element?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0;

    private CameraException CreateUnusableAddressException() => CreateException("sent an address that cannot be used.");
}
