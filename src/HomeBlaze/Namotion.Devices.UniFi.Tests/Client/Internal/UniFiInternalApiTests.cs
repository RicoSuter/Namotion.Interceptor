using System.Net;
using System.Net.Security;
using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Common;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Networking;
using Namotion.Devices.Networking.Tests.Testing;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Model;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Client.Internal;

public class UniFiInternalApiTests
{
    private const string SwitchMac = "00:00:5E:00:53:33";
    private const string GatewayMac = "00:00:5E:00:53:36";
    private const string FirstSwitchMac = "00:00:5E:00:53:32";
    private const string UnlistedSwitchMac = "00:00:5E:00:53:34";
    private const string WifiClientMac = "00:00:5E:00:53:01";
    private const string OtherWifiClientMac = "00:00:5E:00:53:02";
    private const string GuestClientMac = "02:00:5E:00:53:31";
    private const string WiredClientMac = "00:00:5E:00:53:08";
    private const string UnlistedClientMac = "00:00:5E:00:53:03";
    private const string DeviceWarning = "The UniFi internal API request for 'stat/device' failed; its values stay empty until it works again.";

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenTheInternalValuesAreMapped()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = GetDevice(snapshot, SwitchMac);
        Assert.Equal(52.5m, device.Temperature);
        Assert.Equal("7.6.12.17300", device.AvailableFirmwareVersion);
        var poePowers = device.Ports.ToDictionary(port => port.Index, port => port.PoEPower);
        Assert.Equal(8.73m, poePowers[1]);
        Assert.Equal(0m, poePowers[3]);
        Assert.Null(poePowers[9]);
        Assert.Null(poePowers[10]);
        Assert.Null(GetDevice(snapshot, FirstSwitchMac).AvailableFirmwareVersion);
        Assert.Null(GetDevice(snapshot, UnlistedSwitchMac).Temperature);
        Assert.All(GetDevice(snapshot, UnlistedSwitchMac).Ports, port => Assert.Null(port.PoEPower));

        var client = GetClient(snapshot, WifiClientMac);
        Assert.Equal("Wifi 01", client.WifiNetworkName);
        Assert.Equal(-47, client.SignalStrength);
        Assert.Null(GetClient(snapshot, GuestClientMac).WifiNetworkName);
        Assert.Equal(-66, GetClient(snapshot, GuestClientMac).SignalStrength);
        Assert.Null(GetClient(snapshot, WiredClientMac).SignalStrength);
        Assert.Null(GetClient(snapshot, UnlistedClientMac).SignalStrength);
    }

    [Fact]
    public async Task WhenADeviceHasNoTemperatureSensor_ThenItsTemperatureIsNull()
    {
        // Arrange
        const string devices = """
            {"meta":{"rc":"ok"},"data":[{"mac":"00:00:5e:00:53:36","has_temperature":false,"general_temperature":60}]}
            """;
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, HttpStatusCode.OK, devices);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Null(GetDevice(snapshot, GatewayMac).Temperature);
    }

    [Fact]
    public async Task WhenThePollIsApplied_ThenTheSubjectsCarryTheInternalValues()
    {
        // Arrange
        var snapshot = await Fixtures.PollAsync(Fixtures.CreateHandler());
        var console = new UniFiConsole(NullLogger<UniFiConsole>.Instance) { TimeProvider = new FakeTimeProvider() };

        // Act
        console.SnapshotMerger.Apply(snapshot);

        // Assert
        var device = console.Devices[SwitchMac];
        Assert.Equal(52.5m, device.Temperature);
        Assert.Equal("7.6.12.17300", device.AvailableSoftwareUpdate);
        Assert.True(((ISoftwareState)device).HasSoftwareUpdate);
        Assert.Equal(8.73m, device.Ports[1].PoEPower);
        Assert.Null(console.Devices[GatewayMac].Temperature);
        Assert.Null(console.Devices[GatewayMac].AvailableSoftwareUpdate);

        // Wifi 01 and Wifi 03 both serve the network of these clients, so only the reported name tells it.
        Assert.Equal("Wifi 01", console.Clients[WifiClientMac].WifiNetworkName);
        Assert.Equal("Wifi 03", console.Clients[OtherWifiClientMac].WifiNetworkName);
        Assert.Equal(-80, console.Clients[OtherWifiClientMac].SignalStrength);
        Assert.Equal("Wifi 02", console.Clients[GuestClientMac].WifiNetworkName);
        Assert.Null(console.Clients[UnlistedClientMac].WifiNetworkName);
    }

    [Theory]
    [InlineData("\"8.73\"", 8.73)]
    [InlineData("8.73", 8.73)]
    [InlineData("\"n/a\"", null)]
    [InlineData("true", null)]
    [InlineData("{}", null)]
    public async Task WhenThePoEPowerHasAnUnexpectedShape_ThenOnlyThatValueIsAffected(string json, double? expected)
    {
        // Arrange
        var devices = JsonNode.Parse(Fixtures.Read("stat-device.json"))!;
        var switchEntry = devices["data"]!.AsArray().Single(entry => string.Equals(entry!["mac"]!.GetValue<string>(), SwitchMac, StringComparison.OrdinalIgnoreCase))!;
        switchEntry["port_table"]!.AsArray().Single(port => port!["port_idx"]!.GetValue<int>() == 1)!["poe_power"] = JsonNode.Parse(json);
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, HttpStatusCode.OK, devices.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = GetDevice(snapshot, SwitchMac);
        Assert.Equal((decimal?)expected, device.Ports.Single(port => port.Index == 1).PoEPower);
        Assert.Equal(52.5m, device.Temperature);
    }

    [Fact]
    public async Task WhenTheInternalListsHoldNullElements_ThenOnlyThoseAreSkipped()
    {
        // Arrange
        var devices = JsonNode.Parse(Fixtures.Read("stat-device.json"))!;
        var deviceEntries = devices["data"]!.AsArray();
        var switchEntry = deviceEntries.Single(entry => string.Equals(entry!["mac"]!.GetValue<string>(), SwitchMac, StringComparison.OrdinalIgnoreCase))!;
        switchEntry["port_table"]!.AsArray().Insert(0, null);
        deviceEntries.Insert(0, null);
        var clients = JsonNode.Parse(Fixtures.Read("stat-sta.json"))!;
        clients["data"]!.AsArray().Insert(0, null);
        var handler = Fixtures.CreateHandler()
            .Override(Fixtures.InternalDevicesPath, HttpStatusCode.OK, devices.ToJsonString())
            .Override(Fixtures.InternalClientsPath, HttpStatusCode.OK, clients.ToJsonString());

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = GetDevice(snapshot, SwitchMac);
        Assert.Equal(52.5m, device.Temperature);
        Assert.Equal(8.73m, device.Ports.Single(port => port.Index == 1).PoEPower);
        Assert.Equal(-47, GetClient(snapshot, WifiClientMac).SignalStrength);
    }

    [Fact]
    public async Task WhenALargeDeviceResponseHasPoEPowersOfUnexpectedShapes_ThenOnlyThoseValuesAreNull()
    {
        // Arrange
        var devices = JsonNode.Parse(Fixtures.Read("stat-device.json"))!;
        var entries = devices["data"]!.AsArray();
        var switchEntry = entries.Single(entry => string.Equals(entry!["mac"]!.GetValue<string>(), SwitchMac, StringComparison.OrdinalIgnoreCase))!;
        var ports = switchEntry["port_table"]!.AsArray();
        ports.Single(port => port!["port_idx"]!.GetValue<int>() == 1)!["poe_power"] = true;
        ports.Single(port => port!["port_idx"]!.GetValue<int>() == 3)!["poe_power"] = new JsonObject { ["watts"] = 1 };

        // Unknown devices before and after the switch put its ports in the middle of a body read in several buffers.
        var padding = new string('x', 1024);
        for (var index = 0; index < 40; index++)
        {
            entries.Insert(0, new JsonObject { ["mac"] = $"02:00:00:00:00:{index:X2}", ["x_padding"] = padding });
            entries.Add(new JsonObject { ["mac"] = $"02:00:00:00:01:{index:X2}", ["x_padding"] = padding });
        }

        var body = devices.ToJsonString();
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, HttpStatusCode.OK, body);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.True(body.Length > 64 * 1024);
        var device = GetDevice(snapshot, SwitchMac);
        Assert.Null(device.Ports.Single(port => port.Index == 1).PoEPower);
        Assert.Null(device.Ports.Single(port => port.Index == 3).PoEPower);
        Assert.Equal(52.5m, device.Temperature);
        Assert.Equal("7.6.12.17300", device.AvailableFirmwareVersion);
    }

    public static TheoryData<HttpStatusCode, string> FailedResponses => new()
    {
        { HttpStatusCode.InternalServerError, "{}" },
        { HttpStatusCode.NotFound, "" },
        { HttpStatusCode.Unauthorized, "" },
        { HttpStatusCode.Forbidden, "" },
        { HttpStatusCode.OK, "{not json" },
        { HttpStatusCode.OK, """{"meta":{"rc":"error","msg":"api.err.NoSiteContext"},"data":[]}""" },
        { HttpStatusCode.OK, """{"data":[]}""" }
    };

    [Theory]
    [MemberData(nameof(FailedResponses))]
    public async Task WhenTheDeviceRequestFails_ThenOnlyItsValuesAreNull(HttpStatusCode statusCode, string body)
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, statusCode, body);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        var device = GetDevice(snapshot, SwitchMac);
        Assert.Null(device.Temperature);
        Assert.Null(device.AvailableFirmwareVersion);
        Assert.NotEmpty(device.Ports);
        Assert.All(device.Ports, port => Assert.Null(port.PoEPower));
        Assert.NotNull(device.Uptime);
        Assert.Equal("7.6.11", device.FirmwareVersion);
        Assert.Equal(UniFiPoEState.Up, device.Ports.Single(port => port.Index == 1).PoEState);
        Assert.Equal(-47, GetClient(snapshot, WifiClientMac).SignalStrength);
    }

    [Theory]
    [MemberData(nameof(FailedResponses))]
    public async Task WhenTheClientRequestFails_ThenOnlyItsValuesAreNull(HttpStatusCode statusCode, string body)
    {
        // Arrange
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalClientsPath, statusCode, body);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Equal(49, snapshot.Clients.Count);
        Assert.All(snapshot.Clients, client => Assert.Null(client.WifiNetworkName));
        Assert.All(snapshot.Clients, client => Assert.Null(client.SignalStrength));
        var client = GetClient(snapshot, WifiClientMac);
        Assert.Equal("10.0.1.130", client.IpAddress);
        Assert.Equal(UniFiClientConnectionType.Wireless, client.Type);
        Assert.Equal(52.5m, GetDevice(snapshot, SwitchMac).Temperature);
    }

    public static TheoryData<Exception> TransportFailures => new()
    {
        new HttpRequestException("The connection was reset."),
        new HttpRequestException(HttpRequestError.SecureConnectionError, "The TLS handshake failed."),
        new TaskCanceledException("The request timed out.", new TimeoutException())
    };

    [Theory]
    [MemberData(nameof(TransportFailures))]
    public async Task WhenAnInternalRequestFailsInTransport_ThenThePollSucceedsWithoutItsValues(Exception failure)
    {
        // Arrange
        var handler = Fixtures.CreateHandler()
            .Fail(Fixtures.InternalDevicesPath, failure)
            .Fail(Fixtures.InternalClientsPath, failure);

        // Act
        var snapshot = await Fixtures.PollAsync(handler);

        // Assert
        Assert.Null(GetDevice(snapshot, SwitchMac).Temperature);
        Assert.Null(GetClient(snapshot, WifiClientMac).SignalStrength);
        Assert.NotNull(GetDevice(snapshot, SwitchMac).Uptime);
    }

    [Fact]
    public async Task WhenAnInternalResponseBodyStalls_ThenTheRequestTimesOutAndOnlyItsValuesAreNull()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().StallBody(Fixtures.InternalDevicesPath);
        using var connection = Fixtures.CreateConnection(handler, requestTimeout: TimeSpan.FromSeconds(1));

        // Act
        var snapshot = await UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(GetDevice(snapshot, SwitchMac).Temperature);
        Assert.NotNull(GetDevice(snapshot, SwitchMac).Uptime);
        Assert.Equal(-47, GetClient(snapshot, WifiClientMac).SignalStrength);
    }

    [Fact]
    public async Task WhenAnInternalResponseBodyStalls_ThenTheReadFailsWithATimeout()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().StallBody(Fixtures.InternalDevicesPath);
        using var connection = Fixtures.CreateConnection(handler, requestTimeout: TimeSpan.FromSeconds(1));

        // Act
        var read = await connection.Internal.ReadDevicesAsync(Fixtures.Site.InternalReference, CancellationToken.None).AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(read.Items);
        Assert.IsType<TimeoutException>(read.Failure);
    }

    [Fact]
    public async Task WhenAnInternalListIsRead_ThenItsBodyIsStreamedWithoutBuffering()
    {
        // Arrange
        var handler = Fixtures.CreateHandler().StreamOnlyBody(Fixtures.InternalDevicesPath, "stat-device.json");
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        var read = await connection.Internal.ReadDevicesAsync(Fixtures.Site.InternalReference, CancellationToken.None);

        // Assert
        Assert.Null(read.Failure);
        Assert.NotEmpty(read.Items!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnInternalResponseBodyIsLargerThanTheLimit_ThenTheReadReturnsAResponseError(bool isLengthKnown)
    {
        // Arrange
        var handler = Fixtures.CreateHandler().OversizeBody(Fixtures.InternalDevicesPath, isLengthKnown);
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        var read = await connection.Internal.ReadDevicesAsync(Fixtures.Site.InternalReference, CancellationToken.None);

        // Assert
        Assert.Null(read.Items);
        var failure = Assert.IsType<UniFiResponseException>(read.Failure);
        Assert.Equal("The body is larger than 32 MB.", failure.Detail);
    }

    [Fact]
    public async Task WhenTheHandshakeOfAnInternalRequestIsRejected_ThenThePollFailsWithTheRejectedCertificate()
    {
        // Arrange
        using var trusted = TestCertificates.Create();
        using var other = TestCertificates.Create();
        var validator = new PinnedCertificateValidator(CertificateInfo.Create(trusted).Pin);
        var handler = Fixtures.CreateHandler()
            .Fail(Fixtures.InternalDevicesPath, new HttpRequestException(HttpRequestError.SecureConnectionError, "The certificate was rejected."));
        using var connection = new UniFiConnection(handler, "unifi.test", "test-key", NullLogger.Instance, validator);
        validator.Validate(this, other, null, SslPolicyErrors.None);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<UniFiCertificateException>(() => UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None));
        Assert.Equal(CertificateInfo.Create(other).Pin, exception.PresentedPublicKeyPin);
    }

    [Fact]
    public async Task WhenThePollIsCanceledDuringAnInternalRequest_ThenThePollIsCanceled()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        var arrived = handler.Hold(Fixtures.InternalDevicesPath);
        using var connection = Fixtures.CreateConnection(handler);
        using var source = new CancellationTokenSource();
        var poll = UniFiPoller.PollAsync(connection, Fixtures.Site, source.Token);
        await arrived;

        // Act
        await source.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll);
    }

    [Fact]
    public async Task WhenAnInternalRequestKeepsFailing_ThenOneWarningIsLoggedAndItsValuesReturnWhenItWorksAgain()
    {
        // Arrange
        var logger = new RecordingLogger();
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, HttpStatusCode.InternalServerError, "{}");
        using var connection = Fixtures.CreateConnection(handler, logger);
        for (var poll = 0; poll < 3; poll++)
        {
            await UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None);
        }

        var warningsWhileFailing = logger.Warnings;
        handler.Reset(Fixtures.InternalDevicesPath);

        // Act
        var snapshot = await UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None);

        // Assert
        Assert.Equal([DeviceWarning], warningsWhileFailing);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message == "The UniFi internal API request for 'stat/device' works again.");
        Assert.Equal(52.5m, GetDevice(snapshot, SwitchMac).Temperature);
        Assert.Single(logger.Warnings);
    }

    [Fact]
    public async Task WhenThePollFailsAsAWhole_ThenAnInternalFailureIsNotLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var handler = Fixtures.CreateHandler()
            .Override($"/sites/{Fixtures.Site.Id}/networks", HttpStatusCode.InternalServerError, "{}")
            .Override(Fixtures.InternalDevicesPath, HttpStatusCode.InternalServerError, "{}");
        using var connection = Fixtures.CreateConnection(handler, logger);

        // Act
        await Assert.ThrowsAsync<UniFiResponseException>(() => UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None));

        // Assert
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public async Task WhenTheDeviceResponseCannotBeParsed_ThenNoPartOfItIsLogged()
    {
        // Arrange
        const string devices = """
            {"meta":{"rc":"ok"},"data":[{"mac":"00:00:5e:00:53:33","x_authkey":"secret-device-key","has_temperature":"secret-value"}]}
            """;
        var logger = new RecordingLogger();
        var handler = Fixtures.CreateHandler().Override(Fixtures.InternalDevicesPath, HttpStatusCode.OK, devices);
        using var connection = Fixtures.CreateConnection(handler, logger);

        // Act
        var snapshot = await UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None);

        // Assert
        Assert.Null(GetDevice(snapshot, SwitchMac).Temperature);
        Assert.Equal([DeviceWarning], logger.Warnings);
        Assert.All(logger.Entries, entry =>
        {
            var text = entry.Message + entry.Exception;
            Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WhenTheSiteIsPolled_ThenEachInternalListIsReadOnceWithAGetRequestForTheInternalReference()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();

        // Act
        await Fixtures.PollAsync(handler);

        // Assert
        var internalRequests = handler.Requests.Where(request => request.Path.StartsWith("/proxy/network/api/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, internalRequests.Length);
        Assert.All(internalRequests, request => Assert.Equal(HttpMethod.Get, request.Method));
        Assert.Contains(internalRequests, request => request.Path == Fixtures.InternalDevicesPath);
        Assert.Contains(internalRequests, request => request.Path == Fixtures.InternalClientsPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public async Task WhenTheSiteHasNoUsableInternalReference_ThenNoInternalRequestIsSentAndItsValuesAreNull(string? internalReference)
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        var snapshot = await UniFiPoller.PollAsync(connection, new UniFiSite(Fixtures.Site.Id, internalReference), CancellationToken.None);

        // Assert
        Assert.DoesNotContain(handler.Requests, request => request.Path.StartsWith("/proxy/network/api/", StringComparison.Ordinal));
        Assert.Null(GetDevice(snapshot, SwitchMac).Temperature);
        Assert.Null(GetClient(snapshot, WifiClientMac).SignalStrength);
        Assert.NotNull(GetDevice(snapshot, SwitchMac).Uptime);
    }

    [Fact]
    public async Task WhenTheSiteReferenceHasReservedCharacters_ThenItIsSentAsOnePathSegment()
    {
        // Arrange
        var handler = Fixtures.CreateHandler();
        using var connection = Fixtures.CreateConnection(handler);

        // Act
        await UniFiPoller.PollAsync(connection, new UniFiSite(Fixtures.Site.Id, "a/../b?c"), CancellationToken.None);

        // Assert
        Assert.Contains(handler.Requests, request => request.Path == "/proxy/network/api/s/a%2F..%2Fb%3Fc/stat/device" && request.Query.Length == 0);
    }

    [Fact]
    public async Task WhenPolledOverHttps_ThenTheInternalApiIsReadThroughThePinnedConnectionWithTheApiKey()
    {
        // Arrange
        await using var console = await FakeUniFiConsole.StartAsync();
        using var connection = UniFiConnection.Create(new UniFiConnectionOptions(console.HostAddress, FakeUniFiConsole.ApiKey, console.PublicKeyPin), NullLogger.Instance);

        // Act
        var snapshot = await UniFiPoller.PollAsync(connection, Fixtures.Site, CancellationToken.None);

        // Assert
        Assert.Equal(52.5m, GetDevice(snapshot, SwitchMac).Temperature);
        Assert.Equal(-47, GetClient(snapshot, WifiClientMac).SignalStrength);
    }

    private static DeviceInfo GetDevice(UniFiSnapshot snapshot, string macAddress) =>
        snapshot.Devices.Single(device => device.MacAddress == macAddress);

    private static ClientInfo GetClient(UniFiSnapshot snapshot, string macAddress) =>
        snapshot.Clients.Single(client => client.MacAddress == macAddress);
}
