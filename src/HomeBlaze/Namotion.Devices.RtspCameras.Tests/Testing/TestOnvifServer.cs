using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Hosting;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>
/// The ONVIF services of a camera on the loopback interface. Everything but the time needs the login, if there is one, as a
/// digest whose time is the one of the camera. All addresses in the answers name another host than the one that answers.
/// </summary>
public sealed class TestOnvifServer : IAsyncDisposable
{
    /// <summary>The host in the addresses of the answers. Nothing listens there, and it is on the loopback interface as well.</summary>
    public const string AnnouncedHost = "127.0.0.2";

    private const string DevicePath = "/onvif/device_service";
    private const string MediaPath = "/onvif/media_service";
    private const string MovementPath = "/onvif/ptz_service";
    private const string EventsPath = "/onvif/event_service";
    private const string SubscriptionPath = "/event-1";
    private const string BrandNamespace = "urn:brand";

    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(30);
    private static readonly Answer WaitsForNotifications = new(HttpStatusCode.OK, []);

    private static readonly XNamespace Envelope = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Security = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Utility = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private static readonly XNamespace Device = "http://www.onvif.org/ver10/device/wsdl";
    private static readonly XNamespace Media = "http://www.onvif.org/ver10/media/wsdl";
    private static readonly XNamespace MovementService = "http://www.onvif.org/ver20/ptz/wsdl";
    private static readonly XNamespace Events = "http://www.onvif.org/ver10/events/wsdl";
    private static readonly XNamespace Notifications = "http://docs.oasis-open.org/wsn/b-2";
    private static readonly XNamespace Addressing = "http://www.w3.org/2005/08/addressing";
    private static readonly XNamespace Schema = "http://www.onvif.org/ver10/schema";

    private readonly WebApplication _application;
    private readonly TaskCompletionSource _stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<Request> _receivedRequests = new();
    private readonly ConcurrentDictionary<string, bool> _nonces = new();
    private readonly Channel<string> _notifications = Channel.CreateUnbounded<string>();
    private CancellationTokenSource _pulling = new(); // The request that waits for notifications

    public TestOnvifServer()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.Listen(IPAddress.Loopback, 0);
            options.Listen(IPAddress.Loopback, 0);
        });
        _application = builder.Build();
        _application.Run(AnswerAsync);
        _application.Start();
        var ports = _application.Urls.Select(url => new Uri(url).Port).ToList();
        Port = ports[0];
        SubscriptionPort = ports[1];
    }

    public int Port { get; }

    /// <summary>The port in the address of a subscription, which is another one, as with some cameras.</summary>
    public int SubscriptionPort { get; }

    public Uri DeviceAddress => new($"http://127.0.0.1:{Port}{DevicePath}");

    /// <summary>Without a username, no login is needed.</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    /// <summary>Whether the capabilities need no login, which ONVIF allows.</summary>
    public bool HasOpenCapabilities { get; init; }

    /// <summary>How far the clock of the camera is ahead.</summary>
    public TimeSpan ClockOffset { get; set; }

    public IReadOnlyList<Profile> Profiles { get; init; } = [];

    /// <summary>The address of the media service in the answer of the camera.</summary>
    public string? MediaAddress { get; init; }

    /// <summary>The address of the service for pan, tilt and zoom in the answer of the camera, empty for a camera without it.</summary>
    public string? MovementAddress { get; init; }

    /// <summary>The address of the service for events in the answer of the camera, empty for a camera without it.</summary>
    public string? EventsAddress { get; init; }

    /// <summary>The address of a subscription in the answer of the camera.</summary>
    public string? SubscriptionAddress { get; init; }

    /// <summary>
    /// What identifies a subscription in place of its address, as WS-Addressing allows. The camera names it as a reference
    /// parameter and wants it in the header of each request.
    /// </summary>
    public string? SubscriptionId { get; init; }

    /// <summary>The reference parameters of a subscription as XML, in place of the one for <see cref="SubscriptionId"/>.</summary>
    public string? ReferenceParameters { get; init; }

    /// <summary>Whether the camera offers to move to a position what it can move at a speed.</summary>
    public bool OffersPositions { get; init; } = true;

    /// <summary>The elements with the position in the answer about the status of the movement.</summary>
    public string Position { get; init; } = CreatePosition("0", "0");

    /// <summary>What to answer to an action in place of the usual answer, or null for that.</summary>
    public Func<string, Answer?>? AnswerInstead { get; init; }

    /// <summary>What to wait for before an action is answered. Other requests are received and answered in the meantime.</summary>
    public Func<string, Task>? AnswersAfter { get; init; }

    /// <summary>The action that gets no answer.</summary>
    public string? Ignores { get; init; }

    public IReadOnlyList<Request> ReceivedRequests => [.. _receivedRequests];

    /// <summary>What this camera answers to the discovery query.</summary>
    public byte[] CreateDiscoveryAnswer(string name, string model) => Encoding.UTF8.GetBytes(
        $"""
         <e:Envelope xmlns:e="{Envelope}" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:dn="http://www.onvif.org/ver10/network/wsdl">
         <e:Body><d:ProbeMatches><d:ProbeMatch>
         <d:Types>dn:NetworkVideoTransmitter</d:Types>
         <d:Scopes>onvif://www.onvif.org/name/{Uri.EscapeDataString(name)} onvif://www.onvif.org/hardware/{Uri.EscapeDataString(model)}</d:Scopes>
         <d:XAddrs>{DeviceAddress}</d:XAddrs>
         </d:ProbeMatch></d:ProbeMatches></e:Body>
         </e:Envelope>
         """);

    /// <summary>An answer with the given element in its body.</summary>
    public static Answer CreateAnswer(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status, Encoding.UTF8.GetBytes($"""<?xml version="1.0" encoding="utf-8"?><e:Envelope xmlns:e="{Envelope}"><e:Body>{body}</e:Body></e:Envelope>"""));

    public static Answer CreateFault(string code, HttpStatusCode status = HttpStatusCode.BadRequest) => CreateAnswer(
        $"""
         <e:Fault><e:Code><e:Value>e:Sender</e:Value><e:Subcode><e:Value xmlns:ter="http://www.onvif.org/ver10/error">ter:{code}</e:Value></e:Subcode></e:Code>
         <e:Reason><e:Text xml:lang="en">Refused</e:Text></e:Reason></e:Fault>
         """, status);

    /// <summary>A notification about a topic, with the rule that reports it and one value, or no data without its name.</summary>
    public static string CreateNotification(string topic, string? name, string value, string rule = "rule1", string operation = "Changed") =>
        $"""
         <n:NotificationMessage xmlns:n="{Notifications}" xmlns:tns1="http://www.onvif.org/ver10/topics" xmlns:t="{Schema}">
         <n:Topic Dialect="http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet">{topic}</n:Topic>
         <n:Message><t:Message UtcTime="2026-01-01T00:00:00Z" PropertyOperation="{operation}">
         <t:Source><t:SimpleItem Name="VideoSourceConfigurationToken" Value="source1"/><t:SimpleItem Name="Rule" Value="{rule}"/></t:Source>
         {(name is null ? "" : $"""<t:Data><t:SimpleItem Name="{name}" Value="{value}"/></t:Data>""")}
         </t:Message></n:Message></n:NotificationMessage>
         """;

    /// <summary>A position as a camera without zoom reports it, without the names of the units.</summary>
    public static string CreatePosition(string pan, string tilt) => $"""<PanTilt x="{pan}" y="{tilt}" xmlns="{Schema}"/>""";

    /// <summary>The answer to a question for the status of the movement, which does not say whether the camera moves.</summary>
    public static Answer CreateStatus(string position) => CreateAnswer(
        $"""
         <GetStatusResponse xmlns="{MovementService}"><PTZStatus>
         <Position xmlns="{Schema}">{position}</Position>
         <MoveStatus xmlns="{Schema}"><PanTilt>UNKNOWN</PanTilt></MoveStatus>
         <UtcTime xmlns="{Schema}">2026-01-01T00:00:00Z</UtcTime>
         </PTZStatus></GetStatusResponse>
         """);

    /// <summary>
    /// Answers the request for notifications that waits, or the next one, with the given ones. Each request waits until this is
    /// called, whatever time it names.
    /// </summary>
    public void Notify(params ReadOnlySpan<string> notifications) => _notifications.Writer.TryWrite(string.Concat(notifications));

    public async ValueTask DisposeAsync()
    {
        _stopping.TrySetResult();
        _notifications.Writer.Complete();
        await _application.StopAsync(CancellationToken.None);
        await _application.DisposeAsync();
    }

    private async Task AnswerAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(context.RequestAborted);
        var url = new Uri(context.Request.GetEncodedUrl());
        var action = XDocument.Parse(text).Root!.Element(Envelope + "Body")!.Elements().Single();
        var pulling = action.Name == Events + "PullMessages" ? await StartPullingAsync() : CancellationToken.None;

        // Before a test can see the request, because it may then change what the next one is answered.
        var answer = AnswerInstead?.Invoke(action.Name.LocalName) ?? CreateAnswer(url, action);
        _receivedRequests.Enqueue(new Request(url.AbsolutePath, action.Name.LocalName, context.Request.ContentType, text));
        if (action.Name.LocalName == Ignores)
        {
            await _stopping.Task;
            context.Abort();
            return;
        }

        if (AnswersAfter is not null)
        {
            await AnswersAfter(action.Name.LocalName);
        }

        if (ReferenceEquals(answer, WaitsForNotifications))
        {
            try
            {
                answer = CreateAnswer($"""<PullMessagesResponse xmlns="{Events}">{await _notifications.Reader.ReadAsync(pulling)}</PullMessagesResponse>""");
            }
            catch (Exception exception) when (exception is OperationCanceledException or ChannelClosedException)
            {
                // Notifications were asked for again, or the server is disposed.
                context.Abort();
                return;
            }
        }

        context.Response.StatusCode = (int)answer.Status;
        context.Response.ContentType = "application/soap+xml; charset=utf-8";
        context.Response.ContentLength = answer.Body.Length;
        context.Response.Headers.Location = answer.Location;
        await context.Response.Body.WriteAsync(answer.Body, context.RequestAborted);
    }

    /// <summary>
    /// Ends the request that waits for notifications, because its client has usually left it, which can show here only later, and
    /// it would take the next notifications.
    /// </summary>
    private async Task<CancellationToken> StartPullingAsync()
    {
        var pulling = new CancellationTokenSource();
        await Interlocked.Exchange(ref _pulling, pulling).CancelAsync();
        return pulling.Token;
    }

    private Answer CreateAnswer(Uri url, XElement action)
    {
        var path = url.AbsolutePath;
        if (path == DevicePath && action.Name == Device + "GetSystemDateAndTime")
        {
            return CreateAnswer(CreateTime());
        }

        var isOpen = HasOpenCapabilities && action.Name == Device + "GetCapabilities";
        if (Username is not null && !isOpen && !IsAuthorized(action.Document!.Root!.Element(Envelope + "Header")))
        {
            return CreateFault("NotAuthorized");
        }

        return (path, action.Name) switch
        {
            (DevicePath, var name) when name == Device + "GetCapabilities" =>
                CreateAnswer($"""<GetCapabilitiesResponse xmlns="{Device}"><Capabilities>{CreateCapabilities(action.Element(Device + "Category")?.Value)}</Capabilities></GetCapabilitiesResponse>"""),
            (MediaPath, var name) when name == Media + "GetProfiles" =>
                CreateAnswer($"""<GetProfilesResponse xmlns="{Media}">{string.Concat(Profiles.Select(profile => CreateProfile(profile, OffersPositions)))}</GetProfilesResponse>"""),
            (MediaPath, var name) when name == Media + "GetStreamUri" && FindProfile(action) is { } profile =>
                CreateAnswer($"""<GetStreamUriResponse xmlns="{Media}"><MediaUri><Uri xmlns="{Schema}">{new XText(profile.StreamUrl)}</Uri></MediaUri></GetStreamUriResponse>"""),
            (MovementPath, _) when !Profiles.Any(profile => profile.Movement is not null && profile.Token == action.Element(MovementService + "ProfileToken")?.Value) =>
                CreateFault("NoPTZProfile"),
            (MovementPath, var name) when name == MovementService + "GetStatus" => CreateStatus(Position),
            (MovementPath, var name) when name.LocalName is "ContinuousMove" or "AbsoluteMove" or "Stop" =>
                CreateAnswer($"""<{name.LocalName}Response xmlns="{MovementService}"/>"""),
            (EventsPath, var name) when name == Events + "CreatePullPointSubscription" =>
                CreateAnswer($"""<CreatePullPointSubscriptionResponse xmlns="{Events}">{CreateSubscriptionReference()}</CreatePullPointSubscriptionResponse>"""),
            (SubscriptionPath, var name) when url.Port == SubscriptionPort && IsSubscription(url, action) => CreateSubscriptionAnswer(name),
            _ => CreateFault("ActionNotSupported")
        };
    }

    private string CreateSubscriptionReference()
    {
        var address = SubscriptionAddress ?? $"http://{AnnouncedHost}:{SubscriptionPort}{SubscriptionPath}{(SubscriptionId is null ? "?id=1" : "")}";
        var parameters = ReferenceParameters ??
            (SubscriptionId is null ? null : $"""<b:SubscriptionId xmlns:b="{BrandNamespace}">{SubscriptionId}</b:SubscriptionId>""");
        return $"""<SubscriptionReference xmlns:a="{Addressing}"><a:Address>{address}</a:Address>{(parameters is null ? "" : $"<a:ReferenceParameters>{parameters}</a:ReferenceParameters>")}<a:Metadata><Other/></a:Metadata></SubscriptionReference>""";
    }

    private bool IsSubscription(Uri url, XElement action)
    {
        if (SubscriptionId is null)
        {
            return url.Query == "?id=1";
        }

        var parameter = action.Document!.Root!.Element(Envelope + "Header")?.Element(XName.Get("SubscriptionId", BrandNamespace));
        return parameter?.Value == SubscriptionId && parameter.Attribute(Addressing + "IsReferenceParameter")?.Value == "true";
    }

    private static Answer CreateSubscriptionAnswer(XName action)
    {
        if (action == Events + "PullMessages")
        {
            return WaitsForNotifications;
        }

        return action == Notifications + "Renew" || action == Notifications + "Unsubscribe"
            ? CreateAnswer($"""<{action.LocalName}Response xmlns="{Notifications}"/>""")
            : CreateFault("ActionNotSupported");
    }

    private string CreateCapabilities(string? category)
    {
        var media = $"""<Media xmlns="{Schema}"><XAddr>{MediaAddress ?? $"http://{AnnouncedHost}:{Port}{MediaPath}"}</XAddr></Media>""";
        var movement = $"""<PTZ xmlns="{Schema}"><XAddr>{MovementAddress ?? $"http://{AnnouncedHost}:{Port}{MovementPath}"}</XAddr></PTZ>""";
        var events = $"""<Events xmlns="{Schema}"><XAddr>{EventsAddress ?? $"http://{AnnouncedHost}:{Port}{EventsPath}"}</XAddr></Events>""";
        return category switch
        {
            "Media" => media,
            "All" => media + movement + events,
            _ => ""
        };
    }

    private string CreateTime()
    {
        var now = DateTimeOffset.UtcNow + ClockOffset;
        return $"""
                <GetSystemDateAndTimeResponse xmlns="{Device}"><SystemDateAndTime xmlns:t="{Schema}">
                <t:UTCDateTime><t:Time><t:Hour>{now.Hour}</t:Hour><t:Minute>{now.Minute}</t:Minute><t:Second>{now.Second}</t:Second></t:Time>
                <t:Date><t:Year>{now.Year}</t:Year><t:Month>{now.Month}</t:Month><t:Day>{now.Day}</t:Day></t:Date></t:UTCDateTime>
                <t:LocalDateTime><t:Time><t:Hour>1</t:Hour><t:Minute>2</t:Minute><t:Second>3</t:Second></t:Time>
                <t:Date><t:Year>2020</t:Year><t:Month>1</t:Month><t:Day>1</t:Day></t:Date></t:LocalDateTime>
                </SystemDateAndTime></GetSystemDateAndTimeResponse>
                """;
    }

    private static string CreateProfile(Profile profile, bool offersPositions)
    {
        var video = profile.Codec is null
            ? ""
            : $"<t:VideoEncoderConfiguration><t:Encoding>{profile.Codec}</t:Encoding><t:Resolution><t:Width>{profile.Width}</t:Width><t:Height>{profile.Height}</t:Height></t:Resolution></t:VideoEncoderConfiguration>";
        var source = profile.VideoSource is null ? "" : $"<t:SourceToken>{profile.VideoSource}</t:SourceToken>";
        return $"""
                <Profiles {new XAttribute("token", profile.Token)} xmlns:t="{Schema}"><t:Name>Profile</t:Name>
                <t:VideoSourceConfiguration token="configuration">{source}</t:VideoSourceConfiguration>{video}{CreateMovement(profile.Movement, offersPositions)}</Profiles>
                """;
    }

    private static string CreateMovement(CameraMovementCapabilities? movement, bool offersPositions)
    {
        if (movement is null)
        {
            return "";
        }

        var panAndTilt = movement.CanPan && movement.CanTilt ? "http://www.onvif.org/ver10/tptz/PanTiltSpaces/VelocityGenericSpace" : "";
        var zoom = movement.CanZoom ? "http://www.onvif.org/ver10/tptz/ZoomSpaces/VelocityGenericSpace" : "";
        return $"""
                <t:PTZConfiguration token="movement"><t:NodeToken>node</t:NodeToken>{(offersPositions ? CreatePositionSpaces(panAndTilt, zoom) : "")}
                <t:DefaultContinuousPanTiltVelocitySpace>{panAndTilt}</t:DefaultContinuousPanTiltVelocitySpace>
                <t:DefaultContinuousZoomVelocitySpace>{zoom}</t:DefaultContinuousZoomVelocitySpace></t:PTZConfiguration>
                """;
    }

    /// <summary>In the order of the standard, which writes the name of the first one this way.</summary>
    private static string CreatePositionSpaces(string panAndTilt, string zoom) =>
        $"""
         <t:DefaultAbsolutePantTiltPositionSpace>{panAndTilt.Replace("Velocity", "Position", StringComparison.Ordinal)}</t:DefaultAbsolutePantTiltPositionSpace>
         <t:DefaultAbsoluteZoomPositionSpace>{zoom.Replace("Velocity", "Position", StringComparison.Ordinal)}</t:DefaultAbsoluteZoomPositionSpace>
         """;

    private Profile? FindProfile(XElement action)
    {
        var setup = action.Element(Media + "StreamSetup");
        return setup?.Element(Schema + "Stream")?.Value == "RTP-Unicast" && setup.Element(Schema + "Transport")?.Element(Schema + "Protocol")?.Value == "RTSP"
            ? Profiles.SingleOrDefault(profile => profile.Token == action.Element(Media + "ProfileToken")?.Value)
            : null;
    }

    private bool IsAuthorized(XElement? header)
    {
        var login = header?.Element(Security + "Security")?.Element(Security + "UsernameToken");
        var password = login?.Element(Security + "Password");
        var nonce = login?.Element(Security + "Nonce")?.Value;
        var created = login?.Element(Utility + "Created")?.Value;
        if (nonce is null || created is null || login!.Element(Security + "Username")?.Value != Username ||
            password?.Attribute("Type")?.Value.EndsWith("#PasswordDigest", StringComparison.Ordinal) != true)
        {
            return false;
        }

        var digest = SHA1.HashData([.. Convert.FromBase64String(nonce), .. Encoding.UTF8.GetBytes(created + Password)]);
        var time = DateTimeOffset.ParseExact(created, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        return password.Value == Convert.ToBase64String(digest)
            && (DateTimeOffset.UtcNow + ClockOffset - time).Duration() < ClockTolerance
            && _nonces.TryAdd(nonce, true);
    }

    /// <summary>What the camera offers. Without a codec, the profile has no video.</summary>
    public sealed record Profile(
        string Token, string? Codec, int Width, int Height, string StreamUrl,
        CameraMovementCapabilities? Movement = null, string? VideoSource = "source1");

    public sealed record Request(string Path, string Action, string? ContentType, string Text);

    public sealed record Answer(HttpStatusCode Status, byte[] Body, string? Location = null);
}
