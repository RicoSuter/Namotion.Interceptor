using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml.Linq;
using HomeBlaze.Abstractions.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Discovery;

namespace Namotion.Devices.RtspCameras.Tests.Discovery;

public class RtspCameraDiscoveryTests
{
    private const string HostAddress = "192.168.1.123";
    private const string Scopes = "onvif://www.onvif.org/type/video_encoder onvif://www.onvif.org/name/Driveway onvif://www.onvif.org/hardware/Model%201";
    private const string ServiceAddress = "http://192.168.1.123:2020/onvif/device_service";

    [Fact]
    public async Task WhenCamerasAreSearched_ThenTheProbeAsksTheGroupForVideoTransmitters()
    {
        // Arrange
        var udpDiscovery = new FakeUdpDiscovery();

        // Act
        await DiscoverAsync(udpDiscovery);
        await DiscoverAsync(udpDiscovery);

        // Assert
        Assert.Equal(2, udpDiscovery.Multicasts.Count);
        Assert.All(udpDiscovery.Multicasts, multicast => Assert.Equal((IPAddress.Parse("239.255.255.250"), 3702), (multicast.Group, multicast.Port)));
        Assert.All(udpDiscovery.Multicasts, multicast => Assert.InRange(multicast.Request.Length, 1, 1024));

        var probes = udpDiscovery.Multicasts.Select(multicast => XDocument.Parse(Encoding.UTF8.GetString(multicast.Request))).ToArray();
        XNamespace discovery = "http://schemas.xmlsoap.org/ws/2005/04/discovery";
        XNamespace addressing = "http://schemas.xmlsoap.org/ws/2004/08/addressing";
        var types = probes[0].Descendants(discovery + "Probe").Elements(discovery + "Types").Single();
        Assert.Equal("dn:NetworkVideoTransmitter", types.Value);
        Assert.Equal("http://www.onvif.org/ver10/network/wsdl", types.GetNamespaceOfPrefix("dn")?.NamespaceName);
        Assert.Equal("http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe", probes[0].Descendants(addressing + "Action").Single().Value);
        Assert.Equal("urn:schemas-xmlsoap-org:ws:2005:04:discovery", probes[0].Descendants(addressing + "To").Single().Value);

        // A camera ignores a message that it has already seen.
        Assert.NotEqual(
            probes[0].Descendants(addressing + "MessageID").Single().Value,
            probes[1].Descendants(addressing + "MessageID").Single().Value);
    }

    [Fact]
    public async Task WhenACameraAnswers_ThenItIsFoundWithItsNameModelAddressAndPort()
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(Answer())));

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(new RtspCameraDiscoveryResult(HostAddress, 2020, "Driveway", "Model 1"), result);
        Assert.Equal(HostAddress, result.Key);
        Assert.Equal("Driveway", result.DisplayName);
        Assert.Equal("Model 1, 192.168.1.123", result.Detail);
    }

    [Theory]
    [InlineData("utf-8", "\0")]
    [InlineData("utf-8", "\0\0\0")]
    [InlineData("utf-16", "")]
    public async Task WhenAnAnswerEndsWithZeroBytes_ThenTheCameraIsFound(string encoding, string end)
    {
        // Arrange: a camera can send the end of its text along, and in UTF-16 the last character has such a byte.
        var payload = Encoding.GetEncoding(encoding).GetBytes("\uFEFF" + Answer() + end);

        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(new UdpDatagram(payload, IPAddress.Parse(HostAddress))));

        // Assert
        Assert.Equal("Driveway", Assert.Single(results).Name);
    }

    [Fact]
    public async Task WhenTheAnswerHasNoNameAndNoModel_ThenTheCameraIsShownWithItsAddress()
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(
            Datagram(Answer(scopes: "onvif://www.onvif.org/name/ onvif://www.onvif.org/hardware/%20 onvif://www.example.org/name/Other"))));

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(new RtspCameraDiscoveryResult(HostAddress, 2020, null, null), result);
        Assert.Equal("RTSP camera", result.DisplayName);
        Assert.Equal(HostAddress, result.Detail);
    }

    [Theory]
    [InlineData("http://192.168.1.123/onvif/device_service", 80)]
    [InlineData("http://192.168.1.123:8000/a http://192.168.1.123:9000/b", 8000)]
    [InlineData("http://[fe80::1]:1000/a https://192.168.1.123:443/a http://192.168.1.123:8000/a", 8000)]
    [InlineData("https://192.168.1.123:8443/a", 80)]
    [InlineData("http://192.168.1.200:8000/a", 80)]
    [InlineData("http://camera.example.org:8000/a", 80)]
    [InlineData("http://192.168.1.123@192.168.1.200:8000/a", 80)]
    [InlineData("http://192.168.1.123:0/a", 80)]
    [InlineData("http://192.168.1.123:99999/a not-an-address", 80)]
    [InlineData("", 80)]
    public async Task WhenACameraNamesItsAddresses_ThenOnlyThePortOfAnHttpAddressOfTheSenderIsUsed(string addresses, int expectedPort)
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(Answer(addresses: addresses))));

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(HostAddress, result.HostAddress);
        Assert.Equal(expectedPort, result.OnvifPort);
    }

    [Theory]
    [InlineData("Front%20Door%2FLeft", "Front Door/Left")]
    [InlineData("Einfahrt%20S%C3%BCd", "Einfahrt Süd")]
    [InlineData("100%", "100%")]
    [InlineData("%00Drive%0Away%E2%80%AE%7F", "Driveway")]
    public async Task WhenTheNameIsEncoded_ThenItIsDecodedWithoutControlCharacters(string encoded, string expected)
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(Answer(scopes: $"onvif://www.onvif.org/name/{encoded}"))));

        // Assert
        Assert.Equal(expected, Assert.Single(results).Name);
    }

    [Fact]
    public async Task WhenNameAndModelAreTooLong_ThenTheyAreCutBetweenCharacters()
    {
        // Arrange: each camera emoji is a surrogate pair.
        var emojis = string.Concat(Enumerable.Repeat("%F0%9F%93%B7", 100));
        var scopes = $"onvif://www.onvif.org/name/{emojis} onvif://www.onvif.org/hardware/{new string('a', 100)}";

        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(Answer(scopes: scopes))));

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F4F7", 64)), result.Name);
        Assert.Equal(new string('a', 64), result.Model);
    }

    [Theory]
    [InlineData("tds:Device")]
    [InlineData("dn:NetworkVideoDisplay")]
    [InlineData("dn:NetworkVideoTransmitterOther")]
    [InlineData("")]
    public async Task WhenAnotherTypeOfDeviceAnswers_ThenItIsIgnored(string types)
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(Answer(types: types))));

        // Assert
        Assert.Empty(results);
    }

    [Fact]
    public async Task WhenTheCameraIsNotTheFirstMatchOfTheAnswer_ThenOnlyItsOwnValuesAreUsed()
    {
        // Arrange
        var other = Match("dn:NetworkVideoDisplay", "onvif://www.onvif.org/name/Display", "http://192.168.1.123:1000/a");

        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(
            Datagram(Envelope(other + Match("tds:Device dn:NetworkVideoTransmitter", "onvif://www.onvif.org/hardware/Model1", "")))));

        // Assert
        Assert.Equal(new RtspCameraDiscoveryResult(HostAddress, 80, null, "Model1"), Assert.Single(results));
    }

    public static TheoryData<string> DamagedAnswers()
    {
        var answer = Answer();
        return new TheoryData<string>
        {
            "",
            "HTTP/1.1 200 OK",
            "\0\u0001\u0002",
            "<Envelope/>",
            answer[..^10],
            "<!DOCTYPE Envelope [<!ENTITY name \"Driveway\">]>" + answer,
            "<!DOCTYPE Envelope SYSTEM \"http://192.168.1.200/a.dtd\">" + answer,
            "<?xml version=\"1.0\" encoding=\"unknown\"?>" + answer,
            "<?xml version=\"1.0\" encoding=\"utf-7\"?>" + answer,
            "<?xml version=\"1.0\" encoding=\"utf-16\"?>" + answer,
            "<?xml version=\"1.0\" encoding=\"utf-32\"?>" + answer,
            "<?xml version=\"1.0\" encoding=\"\"?>" + answer,
            answer.Replace("<e:Body>", "<e:Body>&name;"),
            answer.Replace("<e:Body>", "<e:Body>" + string.Concat(Enumerable.Repeat("<a>", 100)) + string.Concat(Enumerable.Repeat("</a>", 100))),
            answer.Replace("<e:Body>", "<e:Body>" + new string(' ', 64 * 1024))
        };
    }

    [Theory]
    [MemberData(nameof(DamagedAnswers))]
    public async Task WhenAnAnswerIsDamagedOrBeyondTheLimits_ThenItIsIgnoredAndTheNextIsFound(string damaged)
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(Datagram(damaged, "192.168.1.124"), Datagram(Answer())));

        // Assert
        Assert.Equal(HostAddress, Assert.Single(results).HostAddress);
    }

    [Fact]
    public async Task WhenAnyByteOfAnAnswerIsDamaged_ThenTheSearchDoesNotThrow()
    {
        // Arrange
        var answer = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + Answer());
        var datagrams = Enumerable.Range(0, answer.Length)
            .SelectMany(index => new byte[] { 0x00, 0x20, 0x3C, 0x80, 0xFF }.Select(value =>
            {
                var damaged = answer.ToArray();
                damaged[index] = value;
                return new UdpDatagram(damaged, IPAddress.Parse(HostAddress));
            }))
            .ToArray();

        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(datagrams));

        // Assert
        Assert.All(results, result => Assert.Equal(HostAddress, result.HostAddress));
    }

    [Fact]
    public async Task WhenACameraAnswersTwice_ThenItIsFoundOnce()
    {
        // Act
        var results = await DiscoverAsync(new FakeUdpDiscovery(
            Datagram(Answer()), Datagram(Answer(), "192.168.1.124"), Datagram(Answer())));

        // Assert
        Assert.Equal([HostAddress, "192.168.1.124"], results.Select(result => result.HostAddress));
    }

    [Theory]
    [InlineData("rtsp://192.168.1.123:554/stream1", true)]
    [InlineData("rtsp://192.168.1.123/other", true)]
    [InlineData("rtsp://192.168.1.12:554/stream1", false)]
    [InlineData("rtsp://192.168.1.200/192.168.1.123", false)]
    [InlineData("192.168.1.123", false)]
    [InlineData(null, false)]
    public void WhenACameraHasAStreamAddress_ThenItMatchesByTheHost(string? streamUrl, bool expected)
    {
        // Arrange
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance) { StreamUrl = streamUrl };

        // Act
        var matches = new RtspCameraDiscoveryResult(HostAddress, 2020, null, null).Matches(camera);

        // Assert
        Assert.Equal(expected, matches);
    }

    private static async Task<List<RtspCameraDiscoveryResult>> DiscoverAsync(FakeUdpDiscovery udpDiscovery)
    {
        ISubjectDiscovery discovery = new RtspCameraDiscovery(udpDiscovery);
        return await discovery.DiscoverAsync(CancellationToken.None).Cast<RtspCameraDiscoveryResult>().ToListAsync();
    }

    private static UdpDatagram Datagram(string answer, string senderAddress = HostAddress) =>
        new(Encoding.UTF8.GetBytes(answer), IPAddress.Parse(senderAddress));

    private static string Answer(
        string types = "dn:NetworkVideoTransmitter tds:Device", string scopes = Scopes, string addresses = ServiceAddress) =>
        Envelope(Match(types, scopes, addresses));

    private static string Envelope(string matches) =>
        $"""
         <e:Envelope xmlns:e="http://www.w3.org/2003/05/soap-envelope" xmlns:a="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:dn="http://www.onvif.org/ver10/network/wsdl" xmlns:tds="http://www.onvif.org/ver10/device/wsdl">
         <e:Header><a:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/ProbeMatches</a:Action></e:Header>
         <e:Body><d:ProbeMatches>{matches}</d:ProbeMatches></e:Body>
         </e:Envelope>
         """;

    private static string Match(string types, string scopes, string addresses) =>
        "<d:ProbeMatch><a:EndpointReference><a:Address>urn:uuid:00000000-0000-0000-0000-000000000001</a:Address></a:EndpointReference>" +
        $"<d:Types>{types}</d:Types><d:Scopes>{scopes}</d:Scopes><d:XAddrs>{addresses}</d:XAddrs><d:MetadataVersion>1</d:MetadataVersion></d:ProbeMatch>";

    /// <summary>Answers every multicast request with the datagrams it was created with and records the requests.</summary>
    private sealed class FakeUdpDiscovery(params UdpDatagram[] datagrams) : IUdpDiscovery
    {
        public List<(IPAddress Group, int Port, byte[] Request)> Multicasts { get; } = [];

        public IAsyncEnumerable<UdpDatagram> BroadcastAsync(int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<UdpDatagram> MulticastAsync(
            IPAddress group, int port, ReadOnlyMemory<byte> request, TimeSpan window, CancellationToken cancellationToken)
        {
            Multicasts.Add((group, port, request.ToArray()));
            return YieldAsync(cancellationToken);
        }

        public IAsyncEnumerable<UdpDatagram> ListenAsync(int port, TimeSpan window, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private async IAsyncEnumerable<UdpDatagram> YieldAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var datagram in datagrams)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return datagram;
            }
        }
    }
}
