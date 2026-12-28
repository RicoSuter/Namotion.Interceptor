using HomeBlaze.Abstractions;
using Namotion.Devices.Networking.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Devices.Networking.Tests;

public class NetworkDeviceMatcherTests
{
    private static readonly NetworkDeviceMatcher<TestNetworkClient> Matcher = CreateMatcher(static _ => false);

    [Fact]
    public void WhenAnotherRoutersClientReportsTheMacAddressOfAClient_ThenItDoesNotMatch()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "phone");
        var otherRoutersClient = new TestNetworkClient("AA:AA:AA:00:00:01", "192.168.178.20");

        // Act
        var matches = Matcher.Match([otherRoutersClient], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenADeviceAndAnotherRoutersClientReportTheMacAddressOfAClient_ThenTheDeviceMatches()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "plug");
        var device = new TestNetworkDevice("AA:AA:AA:00:00:01");
        var otherRoutersClient = new TestNetworkClient("AA:AA:AA:00:00:01");

        // Act
        var matches = Matcher.Match([otherRoutersClient, device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenASubjectIsBothANetworkClientAndANetworkAdapter_ThenItDoesNotMatch()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "phone");
        var misdeclared = new TestNetworkClientAndAdapter("AA:AA:AA:00:00:01");

        // Act
        var matches = Matcher.Match([misdeclared], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Theory]
    [InlineData("AA:AA:AA:00:00:01")]
    [InlineData("aa-aa-aa-00-00-01")]
    [InlineData("aaaa.aa00.0001")]
    [InlineData("AAAAAA000001")]
    public void WhenADeviceReportsTheMacAddressOfAClientInAnyNotation_ThenItMatchesThatClient(string macAddress)
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var device = new TestNetworkDevice(macAddress);

        // Act
        var matches = Matcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Theory]
    [InlineData("AA:AA:AA:00:00:09")]
    [InlineData("not a MAC address")]
    public void WhenAConnectedDeviceReportsAMacAddressOfNoClient_ThenItMatchesByItsIpAddress(string macAddress)
    {
        // Arrange
        // A device with several interfaces can report the MAC address of another one than the router sees.
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var device = new TestNetworkDevice(macAddress, "192.168.178.20");

        // Act
        var matches = Matcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Fact]
    public void WhenADeviceIsNotConnected_ThenItDoesNotMatchTheClientThatHasItsOldAddressNow()
    {
        // Arrange
        var phone = CreateClient("AA:AA:AA:00:00:03", "192.168.178.20", "phone");
        var device = new TestNetworkDevice(hostAddress: "192.168.178.20") { IsConnected = false };

        // Act
        var matches = Matcher.Match([device], [phone]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenTwoPresentClientsHaveTheHostName_ThenNeitherMatches()
    {
        // Arrange
        var first = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var second = CreateClient("AA:AA:AA:00:00:02", "192.168.178.21", "laptop");
        var device = new TestNetworkDevice(hostAddress: "laptop.example.lan");

        // Act
        var matches = Matcher.Match([device], [first, second]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenAClientHasNoIpAddress_ThenItMatchesByItsHostName()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", null, "laptop");
        var device = new TestNetworkDevice(ipAddress: "192.168.178.20", hostAddress: "laptop");

        // Act
        var matches = Matcher.Match([device], [client]);

        // Assert
        Assert.Same(device, matches[client]);
    }

    [Theory]
    [InlineData(null, "192.168.178.20")]
    [InlineData("192.168.178.20", null)]
    [InlineData(null, "192.168.178.20:80")]
    [InlineData(null, "Laptop")]
    [InlineData(null, "laptop.example.lan")]
    [InlineData(null, "laptop:8080")]
    public void WhenADeviceReportsNoMacAddress_ThenItMatchesByIpAddressOrHostName(string? ipAddress, string? hostAddress)
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var other = CreateClient("AA:AA:AA:00:00:02", "192.168.178.21", "desktop");
        var device = new TestNetworkDevice(null, ipAddress, hostAddress);

        // Act
        var matches = Matcher.Match([device], [client, other]);

        // Assert
        Assert.Equal(client, Assert.Single(matches).Key);
    }

    [Fact]
    public void WhenAnAbsentAndAPresentClientHaveTheIpAddress_ThenThePresentOneMatches()
    {
        // Arrange
        var absent = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "old-laptop", isPresent: false);
        var present = CreateClient("AA:AA:AA:00:00:02", "192.168.178.20", "laptop");
        var device = new TestNetworkDevice(hostAddress: "192.168.178.20");

        // Act
        var matches = Matcher.Match([device], [absent, present]);

        // Assert
        Assert.Equal(present, Assert.Single(matches).Key);
    }

    [Fact]
    public void WhenTwoAbsentClientsHaveTheIpAddress_ThenNeitherMatches()
    {
        // Arrange
        var first = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop", isPresent: false);
        var second = CreateClient("AA:AA:AA:00:00:02", "192.168.178.20", "desktop", isPresent: false);
        var device = new TestNetworkDevice(hostAddress: "192.168.178.20");

        // Act
        var matches = Matcher.Match([device], [first, second]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenTwoDevicesMatchOneClient_ThenTheClientMatchesNeitherInAnyOrder()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var first = new TestNetworkDevice(hostAddress: "192.168.178.20");
        var second = new TestNetworkDevice(hostAddress: "laptop");
        var third = new TestNetworkDevice(hostAddress: "192.168.178.20");

        // Act
        var forward = Matcher.Match([first, second, third], [client]);
        var backward = Matcher.Match([third, second, first], [client]);

        // Assert
        Assert.Empty(forward);
        Assert.Empty(backward);
    }

    [Fact]
    public void WhenOneDeviceMatchesByMacAddressAndAnotherByHost_ThenTheMacAddressMatchWins()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var byHost = new TestNetworkDevice(hostAddress: "192.168.178.20");
        var byMacAddress = new TestNetworkDevice("AA:AA:AA:00:00:01");

        // Act
        var matches = Matcher.Match([byHost, byMacAddress], [client]);

        // Assert
        Assert.Same(byMacAddress, matches[client]);
    }

    [Fact]
    public void WhenTheSubjectsAreClientsOfARouter_ThenTheyAreNeverMatched()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var sameClient = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");

        // Act
        var matches = Matcher.Match([sameClient, client], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenASubjectBelongsToTheRouter_ThenItIsNeverMatched()
    {
        // Arrange
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var accessPoint = new TestNetworkDevice("AA:AA:AA:00:00:01", "192.168.178.20", "192.168.178.20");
        var matcher = CreateMatcher(subject => ReferenceEquals(subject, accessPoint));

        // Act
        var matches = matcher.Match([accessPoint], [client]);

        // Assert
        Assert.Empty(matches);
    }

    [Fact]
    public void WhenDevicePathsAreApplied_ThenAMatchedClientHoldsTheCanonicalPathOfTheDevice()
    {
        // Arrange
        var context = CreateContext();
        var device = new TestNetworkDevice("AA:AA:AA:00:00:01");
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        var other = CreateClient("AA:AA:AA:00:00:02", "192.168.178.21", "desktop");
        context.AddService<ISubjectPathResolver>(new FakePathResolver(device, "/Devices/Laptop.json"));
        Attach(context, device);

        // Act
        Matcher.ApplyDevicePaths(context, [client, other]);

        // Assert
        Assert.Equal("/Devices/Laptop.json", client.DevicePath);
        Assert.Null(other.DevicePath);
    }

    [Fact]
    public void WhenTheDeviceNoLongerMatches_ThenApplyingDevicePathsClearsThePath()
    {
        // Arrange
        var context = CreateContext();
        var device = new TestNetworkDevice("AA:AA:AA:00:00:01");
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        context.AddService<ISubjectPathResolver>(new FakePathResolver(device, "/Devices/Laptop.json"));
        Attach(context, device);
        Matcher.ApplyDevicePaths(context, [client]);

        // Act
        device.MacAddress = "AA:AA:AA:00:00:09";
        Matcher.ApplyDevicePaths(context, [client]);

        // Assert
        Assert.Null(client.DevicePath);
    }

    [Fact]
    public void WhenNoPathResolverIsRegistered_ThenApplyingDevicePathsSetsNoPath()
    {
        // Arrange
        var context = CreateContext();
        var device = new TestNetworkDevice("AA:AA:AA:00:00:01");
        var client = CreateClient("AA:AA:AA:00:00:01", "192.168.178.20", "laptop");
        client.DevicePath = "/Devices/Previous.json";
        Attach(context, device);

        // Act
        Matcher.ApplyDevicePaths(context, [client]);

        // Assert
        Assert.Equal("/Devices/Previous.json", client.DevicePath);
    }

    private static NetworkDeviceMatcher<TestNetworkClient> CreateMatcher(Func<IInterceptorSubject, bool> isRouterSubject) =>
        new(static client => client.HostName, isRouterSubject, static (client, path) => client.DevicePath = path);

    private static TestNetworkClient CreateClient(string macAddress, string? ipAddress, string hostName, bool isPresent = true) =>
        new(macAddress, ipAddress, hostName, isPresent);

    private static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

    private static void Attach(IInterceptorSubjectContext context, IInterceptorSubject subject)
    {
        subject.Context.AddFallbackContext(context);
        Assert.NotNull(subject.TryGetRegisteredSubject());
    }

    private sealed class FakePathResolver(IInterceptorSubject device, string devicePath) : ISubjectPathResolver
    {
        public string? GetPath(IInterceptorSubject subject, PathStyle style) => ReferenceEquals(subject, device) ? devicePath : null;

        public IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style) =>
            GetPath(subject, style) is { } path ? [path] : [];

        public IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null) =>
            path == devicePath ? device : null;
    }
}
