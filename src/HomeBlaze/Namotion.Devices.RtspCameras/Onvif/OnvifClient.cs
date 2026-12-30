using System.Globalization;
using System.Net;
using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Asks a camera over ONVIF. Every failure is a <see cref="CameraException"/> with a message for the user, which names only
/// the host and the port of <paramref name="deviceAddress"/>. That is also the only host that is contacted: of the addresses
/// that the camera names, only the port, the path and the query are used. Not thread-safe.
/// </summary>
/// <param name="httpClient">A client of <see cref="CreateHttpClient"/>.</param>
/// <param name="deviceAddress">The address of the device service, over http.</param>
/// <param name="username">Null or empty for a camera without a login.</param>
/// <param name="password">The password of the user, which is only sent as a digest.</param>
/// <param name="timeProvider">The clock that measures how long an answer takes.</param>
internal sealed class OnvifClient(HttpClient httpClient, Uri deviceAddress, string? username, string? password, TimeProvider timeProvider)
{
    private const string Unreadable = "sent data that cannot be read.";
    private const int MaximumAnswerBytes = 256 * 1024;
    private const int MaximumStreams = 64;

    private const int MaximumYear = 2100; // A clock that was never set is in the past

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    private TimeSpan? _clockOffset;

    /// <summary>
    /// Creates a client that follows no redirect and uses no proxy, because either could pass the login to another host, and
    /// that refuses an answer above 256 kB.
    /// </summary>
    public static HttpClient CreateHttpClient() =>
        new(new SocketsHttpHandler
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

    /// <summary>Reads how the camera offers its video, in the order of the camera.</summary>
    public async Task<OnvifMediaProfile[]> GetMediaProfilesAsync(CancellationToken cancellationToken)
    {
        var capabilities = await SendAsync(
            deviceAddress,
            XElement.Parse("""<GetCapabilities xmlns="http://www.onvif.org/ver10/device/wsdl"><Category>Media</Category></GetCapabilities>"""),
            cancellationToken).ConfigureAwait(false);
        var mediaAddress = MoveToHost(OnvifMessage.Find(capabilities, "Capabilities", "Media", "XAddr")?.Value, "http");

        var answer = await SendAsync(
            mediaAddress, XElement.Parse("""<GetProfiles xmlns="http://www.onvif.org/ver10/media/wsdl"/>"""), cancellationToken).ConfigureAwait(false);
        var profiles = answer.Elements().Where(element => element.Name.LocalName == "Profiles").Select(ReadProfile).ToArray();
        if (profiles.Count(profile => profile.IsH264) > MaximumStreams)
        {
            throw CreateException($"offers more than {MaximumStreams} streams.");
        }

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

    /// <summary>Sends a request with the login, if there is one, and returns the element in the body of the answer.</summary>
    /// <param name="serviceAddress">The address of the service, on the host of the device service.</param>
    /// <param name="request">The element for the body, whose name is the one of the action.</param>
    /// <param name="cancellationToken">Ends the request with an <see cref="OperationCanceledException"/>.</param>
    public async Task<XElement> SendAsync(Uri serviceAddress, XElement request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(username))
        {
            return await SendAsync(serviceAddress, null, request, cancellationToken).ConfigureAwait(false);
        }

        // A camera refuses a login whose time is not its own, and many have a wrong clock.
        _clockOffset ??= await ReadClockOffsetAsync(cancellationToken).ConfigureAwait(false);
        var login = OnvifSecurityHeader.Create(username, password, timeProvider.GetUtcNow() + _clockOffset.Value);
        return await SendAsync(serviceAddress, login, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A failure with a message for the user: the camera, followed by the problem as the rest of the sentence.</summary>
    public CameraException CreateException(string problem, Exception? innerException = null) =>
        new($"The camera at {deviceAddress.Host}:{deviceAddress.Port} {problem}", innerException);

    private async Task<Uri> GetStreamUrlAsync(Uri mediaAddress, string token, CancellationToken cancellationToken)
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
        return StreamAddress.TryParse(streamUrl.AbsoluteUri, out _, out _) ? streamUrl : throw CreateUnusableAddressException();
    }

    /// <summary>
    /// Returns how far the clock of the camera is ahead, or zero when the camera answers anything but a usable time, such
    /// as a refusal without a login.
    /// </summary>
    private async Task<TimeSpan> ReadClockOffsetAsync(CancellationToken cancellationToken)
    {
        var request = XElement.Parse("""<GetSystemDateAndTime xmlns="http://www.onvif.org/ver10/device/wsdl"/>""");
        var (_, answer) = await ExchangeAsync(deviceAddress, null, request, cancellationToken).ConfigureAwait(false);
        var parts = answer?.Descendants().FirstOrDefault(element => element.Name.LocalName == "UTCDateTime")?.Descendants()
            .Where(element => !element.HasElements)
            .ToLookup(element => element.Name.LocalName, element => element.Value);
        var isRead = DateTimeOffset.TryParseExact(
            $"{Part("Year")}-{Part("Month")}-{Part("Day")} {Part("Hour")}:{Part("Minute")}:{Part("Second")}",
            "yyyy-M-d H:m:s", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time);
        return isRead && time.Year <= MaximumYear ? time - timeProvider.GetUtcNow() : TimeSpan.Zero;

        string? Part(string name) => parts?[name].FirstOrDefault();
    }

    private async Task<XElement> SendAsync(Uri serviceAddress, XElement? login, XElement request, CancellationToken cancellationToken)
    {
        var (status, body) = await ExchangeAsync(serviceAddress, login, request, cancellationToken).ConfigureAwait(false);
        return ReadAnswer(status, body, request.Name.LocalName);
    }

    /// <summary>Returns whatever the camera answers, without a body when that cannot be read. Throws only when there is no answer.</summary>
    private async Task<(HttpStatusCode Status, XElement? Body)> ExchangeAsync(
        Uri serviceAddress, XElement? login, XElement request, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(AnswerTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, serviceAddress) { Content = OnvifMessage.Create(request, login) };
            using var response = await httpClient.SendAsync(message, cancellation.Token).ConfigureAwait(false);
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

    private XElement ReadAnswer(HttpStatusCode status, XElement? body, string action)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || OnvifMessage.IsLoginFault(body))
        {
            throw CreateException("refused the login.");
        }

        if (status != HttpStatusCode.OK)
        {
            throw CreateException($"answered with error {(int)status}.");
        }

        return body?.Name.LocalName == action + "Response" ? body : throw CreateException(Unreadable);
    }

    private static OnvifMediaProfile ReadProfile(XElement profile)
    {
        var video = OnvifMessage.Find(profile, "VideoEncoderConfiguration");
        return new OnvifMediaProfile(
            profile.Attribute("token")?.Value ?? "", null,
            ReadSize(OnvifMessage.Find(video, "Resolution", "Width")), ReadSize(OnvifMessage.Find(video, "Resolution", "Height")),
            OnvifMessage.Find(video, "Encoding")?.Value,
            OnvifMessage.Find(profile, "PTZConfiguration") is not null,
            OnvifMessage.Find(profile, "VideoSourceConfiguration", "SourceToken")?.Value);
    }

    private static int ReadSize(XElement? element) =>
        int.TryParse(element?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0;

    /// <summary>
    /// Returns the address with the host of the device service and without a login, because a camera behind another network
    /// names an address that is not reachable, and a compromised one could name any host.
    /// </summary>
    private Uri MoveToHost(string? address, string scheme) =>
        Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == scheme && url.Host.Length > 0
            ? new UriBuilder(url) { Host = deviceAddress.Host, UserName = "", Password = "", Fragment = "" }.Uri
            : throw CreateUnusableAddressException();

    private CameraException CreateUnusableAddressException() => CreateException("sent an address that cannot be used.");
}
