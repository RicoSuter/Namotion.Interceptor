using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using HomeBlaze.Cameras.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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

    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(30);

    private static readonly XNamespace Envelope = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Security = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Utility = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private static readonly XNamespace Device = "http://www.onvif.org/ver10/device/wsdl";
    private static readonly XNamespace Media = "http://www.onvif.org/ver10/media/wsdl";
    private static readonly XNamespace MovementService = "http://www.onvif.org/ver20/ptz/wsdl";
    private static readonly XNamespace Schema = "http://www.onvif.org/ver10/schema";

    private readonly WebApplication _application;
    private readonly TaskCompletionSource _stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<Request> _receivedRequests = new();
    private readonly ConcurrentDictionary<string, bool> _nonces = new();

    public TestOnvifServer()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        _application = builder.Build();
        _application.Run(AnswerAsync);
        _application.Start();
        Port = new Uri(_application.Urls.Single()).Port;
    }

    public int Port { get; }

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

    public async ValueTask DisposeAsync()
    {
        _stopping.TrySetResult();
        await _application.StopAsync();
        await _application.DisposeAsync();
    }

    private async Task AnswerAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(context.RequestAborted);
        var path = context.Request.Path.ToString();
        var action = XDocument.Parse(text).Root!.Element(Envelope + "Body")!.Elements().Single();
        _receivedRequests.Enqueue(new Request(path, action.Name.LocalName, context.Request.ContentType, text));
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

        var answer = AnswerInstead?.Invoke(action.Name.LocalName) ?? CreateAnswer(path, action);
        context.Response.StatusCode = (int)answer.Status;
        context.Response.ContentType = "application/soap+xml; charset=utf-8";
        context.Response.ContentLength = answer.Body.Length;
        context.Response.Headers.Location = answer.Location;
        await context.Response.Body.WriteAsync(answer.Body, context.RequestAborted);
    }

    private Answer CreateAnswer(string path, XElement action)
    {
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
                CreateAnswer($"""<GetProfilesResponse xmlns="{Media}">{string.Concat(Profiles.Select(CreateProfile))}</GetProfilesResponse>"""),
            (MediaPath, var name) when name == Media + "GetStreamUri" && FindProfile(action) is { } profile =>
                CreateAnswer($"""<GetStreamUriResponse xmlns="{Media}"><MediaUri><Uri xmlns="{Schema}">{new XText(profile.StreamUrl)}</Uri></MediaUri></GetStreamUriResponse>"""),
            (MovementPath, var name) when name == MovementService + "ContinuousMove" || name == MovementService + "Stop" =>
                Profiles.Any(profile => profile.Movement is not null && profile.Token == action.Element(MovementService + "ProfileToken")?.Value)
                    ? CreateAnswer($"""<{name.LocalName}Response xmlns="{MovementService}"/>""")
                    : CreateFault("NoPTZProfile"),
            _ => CreateFault("ActionNotSupported")
        };
    }

    private string CreateCapabilities(string? category)
    {
        var media = $"""<Media xmlns="{Schema}"><XAddr>{MediaAddress ?? $"http://{AnnouncedHost}:{Port}{MediaPath}"}</XAddr></Media>""";
        var movement = $"""<PTZ xmlns="{Schema}"><XAddr>{MovementAddress ?? $"http://{AnnouncedHost}:{Port}{MovementPath}"}</XAddr></PTZ>""";
        return category switch
        {
            "Media" => media,
            "All" => media + movement,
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

    private static string CreateProfile(Profile profile)
    {
        var video = profile.Codec is null
            ? ""
            : $"<t:VideoEncoderConfiguration><t:Encoding>{profile.Codec}</t:Encoding><t:Resolution><t:Width>{profile.Width}</t:Width><t:Height>{profile.Height}</t:Height></t:Resolution></t:VideoEncoderConfiguration>";
        var source = profile.VideoSource is null ? "" : $"<t:SourceToken>{profile.VideoSource}</t:SourceToken>";
        return $"""
                <Profiles {new XAttribute("token", profile.Token)} xmlns:t="{Schema}"><t:Name>Profile</t:Name>
                <t:VideoSourceConfiguration token="configuration">{source}</t:VideoSourceConfiguration>{video}{CreateMovement(profile.Movement)}</Profiles>
                """;
    }

    private static string CreateMovement(CameraMovementCapabilities? movement)
    {
        if (movement is null)
        {
            return "";
        }

        var panAndTilt = movement.CanPan && movement.CanTilt ? "http://www.onvif.org/ver10/tptz/PanTiltSpaces/VelocityGenericSpace" : "";
        var zoom = movement.CanZoom ? "http://www.onvif.org/ver10/tptz/ZoomSpaces/VelocityGenericSpace" : "";
        return $"""
                <t:PTZConfiguration token="movement"><t:NodeToken>node</t:NodeToken>
                <t:DefaultContinuousPanTiltVelocitySpace>{panAndTilt}</t:DefaultContinuousPanTiltVelocitySpace>
                <t:DefaultContinuousZoomVelocitySpace>{zoom}</t:DefaultContinuousZoomVelocitySpace></t:PTZConfiguration>
                """;
    }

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
