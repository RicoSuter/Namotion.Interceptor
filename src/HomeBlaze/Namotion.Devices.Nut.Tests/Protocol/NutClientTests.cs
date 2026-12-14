using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Nut.Protocol;
using Namotion.Devices.Nut.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Nut.Tests.Protocol;

public class NutClientTests
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private static async Task<NutClient> ConnectAsync(FakeUpsd fake, TimeProvider? timeProvider = null)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(IPAddress.Loopback, fake.Port);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new NutClient(new NetworkStream(socket, ownsSocket: true), timeProvider ?? TimeProvider.System, RequestTimeout);
    }

    [Fact]
    public async Task WhenListingUps_ThenNamesAndDescriptionsAreReturned()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        fake.SetUps("rack", "CP1600 \"rack\" unit", new Dictionary<string, string>());
        fake.SetUps("desk", "Desk UPS", new Dictionary<string, string>());
        await using var client = await ConnectAsync(fake);

        // Act
        var entries = await client.ListUpsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(
            [new NutUpsEntry("rack", "CP1600 \"rack\" unit"), new NutUpsEntry("desk", "Desk UPS")],
            entries);
    }

    [Fact]
    public async Task WhenListingVariables_ThenAllVariablesAreReturned()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        fake.SetUps("ups", "Test", new Dictionary<string, string>
        {
            ["battery.charge"] = "100",
            ["device.mfr"] = "CPS",
        });
        await using var client = await ConnectAsync(fake);

        // Act
        var variables = await client.ListVariablesAsync("ups", CancellationToken.None);

        // Assert
        Assert.Equal(2, variables.Count);
        Assert.Equal("100", variables["battery.charge"]);
        Assert.Equal("CPS", variables["device.mfr"]);
    }

    [Fact]
    public async Task WhenServerRepliesWithError_ThenNutExceptionCarriesTheCode()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        fake.SetUps("ups", "Test", new Dictionary<string, string>());
        fake.SetError("ups", "DATA-STALE");
        await using var client = await ConnectAsync(fake);

        // Act
        var exception = await Assert.ThrowsAsync<NutException>(() => client.ListVariablesAsync("ups", CancellationToken.None));

        // Assert
        Assert.Equal("DATA-STALE", exception.Code);
    }

    [Fact]
    public async Task WhenLineExceeds64KiB_ThenProtocolExceptionIsThrown()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        fake.SetUps("ups", "Test", new Dictionary<string, string> { ["device.mfr"] = new string('x', 70_000) });
        await using var client = await ConnectAsync(fake);

        // Act & Assert
        await Assert.ThrowsAsync<NutProtocolException>(() => client.ListVariablesAsync("ups", CancellationToken.None));
    }

    [Fact]
    public async Task WhenServerNeverAnswers_ThenTimeoutExceptionAfterRequestTimeout()
    {
        // Arrange
        await using var fake = new FakeUpsd { NeverAnswer = true };
        var timeProvider = new FakeTimeProvider();
        await using var client = await ConnectAsync(fake, timeProvider);
        var listing = client.ListUpsAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => fake.ReceivedLines.Contains("LIST UPS"));

        // Act
        timeProvider.Advance(RequestTimeout);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => listing);
    }

    [Fact]
    public async Task WhenServerClosesMidResponse_ThenProtocolExceptionIsThrown()
    {
        // Arrange
        await using var fake = new FakeUpsd { CloseMidResponse = true };
        fake.SetUps("ups", "Test", new Dictionary<string, string> { ["device.mfr"] = "CPS" });
        await using var client = await ConnectAsync(fake);

        // Act & Assert
        await Assert.ThrowsAsync<NutProtocolException>(() => client.ListVariablesAsync("ups", CancellationToken.None));
    }

    [Fact]
    public async Task WhenListingVariablesOfUpsWithSpace_ThenNameIsQuoted()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        fake.SetUps("my ups", "Test", new Dictionary<string, string> { ["device.mfr"] = "CPS" });
        await using var client = await ConnectAsync(fake);

        // Act
        var variables = await client.ListVariablesAsync("my ups", CancellationToken.None);

        // Assert
        Assert.Equal("CPS", variables["device.mfr"]);
        Assert.Contains("LIST VAR \"my ups\"", fake.ReceivedLines);
    }

    [Fact]
    public async Task WhenLoggingOut_ThenLogoutIsSent()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        await using var client = await ConnectAsync(fake);

        // Act
        await client.LogoutAsync(CancellationToken.None);

        // Assert
        Assert.Contains("LOGOUT", fake.ReceivedLines);
    }

    [Fact]
    public async Task WhenLoggingOutOnAClosedConnection_ThenNoExceptionIsThrown()
    {
        // Arrange
        await using var fake = new FakeUpsd();
        await using var client = await ConnectAsync(fake);
        await client.ListUpsAsync(CancellationToken.None);
        fake.DropConnections();

        // Act
        var exception = await Record.ExceptionAsync(() => client.LogoutAsync(CancellationToken.None));

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task WhenTheServerClosesTheConnectionOnLogoutWithoutReply_ThenNoExceptionIsThrown()
    {
        // Arrange
        await using var fake = new FakeUpsd { CloseOnLogoutWithoutReply = true };
        await using var client = await ConnectAsync(fake);
        await client.ListUpsAsync(CancellationToken.None);

        // Act
        var exception = await Record.ExceptionAsync(() => client.LogoutAsync(CancellationToken.None));

        // Assert
        Assert.Null(exception);
        Assert.Contains("LOGOUT", fake.ReceivedLines);
    }
}
