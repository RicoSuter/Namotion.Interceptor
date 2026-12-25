using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Server;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Testing;

namespace Namotion.Matter.Tests.Server;

public class MatterServerControllerConnectTests
{
    [Fact]
    public async Task WhenServerSendsServerInfo_ThenConnectReturnsIt()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();

        // Act
        await using var controller = await MatterServerController.ConnectAsync(server.Url);

        // Assert
        Assert.Equal(new MatterServerInfo(15, 11, "fake/1.0", false, true, true), controller.ServerInfo);
    }

    [Fact]
    public async Task WhenServerSchemaIsOlderThanRequired_ThenConnectThrows()
    {
        // Arrange
        const int olderSchemaVersion = MatterServerMessages.MinimumServerSchemaVersion - 1;
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = FakeMatterServer.CreateServerInfo(schemaVersion: olderSchemaVersion, minSupportedSchemaVersion: 11);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotSupportedException>(() => MatterServerController.ConnectAsync(server.Url));
        Assert.Contains($"schema version {olderSchemaVersion.ToString(CultureInfo.InvariantCulture)},", exception.Message);
    }

    [Fact]
    public async Task WhenServerRequiresNewerClient_ThenConnectThrows()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = FakeMatterServer.CreateServerInfo(schemaVersion: 20, minSupportedSchemaVersion: MatterServerMessages.ClientSchemaVersion + 1);

        // Act & Assert
        await Assert.ThrowsAsync<NotSupportedException>(() => MatterServerController.ConnectAsync(server.Url));
    }

    [Fact]
    public async Task WhenServerSendsNoServerInfo_ThenConnectTimesOut()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var options = new MatterServerOptions { ConnectTimeout = TimeSpan.FromSeconds(30), TimeProvider = timeProvider };
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = null;
        var connect = MatterServerController.ConnectAsync(server.Url, options);
        await server.WaitForClientAsync();

        // Act
        timeProvider.Advance(options.ConnectTimeout);

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => connect.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenCallerCancelsConnecting_ThenOperationCanceledExceptionCarriesTheCallersToken()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = null;
        using var cancellation = new CancellationTokenSource();
        var connect = MatterServerController.ConnectAsync(server.Url, cancellationToken: cancellation.Token);
        await server.WaitForClientAsync();

        // Act
        await cancellation.CancelAsync();

        // Assert
        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(TestTimeouts.Default));
        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task WhenServerClosesBeforeServerInfo_ThenConnectThrowsWebSocketException()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = null;
        server.CloseClient();

        // Act & Assert
        await Assert.ThrowsAsync<WebSocketException>(() => MatterServerController.ConnectAsync(server.Url));
    }

    [Fact]
    public async Task WhenServerInfoIsMalformed_ThenConnectThrowsMatterException()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfo = new JsonObject { ["schema_version"] = "not a number" };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => MatterServerController.ConnectAsync(server.Url));
        Assert.IsType<InvalidOperationException>(exception.InnerException);
    }

    [Fact]
    public async Task WhenServerRefusesConnection_ThenConnectThrowsWebSocketException()
    {
        // Arrange
        var url = new Uri($"ws://127.0.0.1:{LoopbackPorts.GetFreePort()}/ws");

        // Act & Assert
        await Assert.ThrowsAsync<WebSocketException>(() => MatterServerController.ConnectAsync(url));
    }

    public static TheoryData<string, MatterServerOptions> InvalidOptions
    {
        get
        {
            // CancellationTokenSource and the keep-alive timer accept at most uint.MaxValue - 1 milliseconds.
            var tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);
            return new TheoryData<string, MatterServerOptions>
            {
                { nameof(MatterServerOptions.ConnectTimeout), new MatterServerOptions { ConnectTimeout = TimeSpan.Zero } },
                { nameof(MatterServerOptions.ConnectTimeout), new MatterServerOptions { ConnectTimeout = tooLong } },
                { nameof(MatterServerOptions.RequestTimeout), new MatterServerOptions { RequestTimeout = TimeSpan.Zero } },
                { nameof(MatterServerOptions.RequestTimeout), new MatterServerOptions { RequestTimeout = tooLong } },
                { nameof(MatterServerOptions.MaxMessageSize), new MatterServerOptions { MaxMessageSize = 0 } },
                { nameof(MatterServerOptions.KeepAliveInterval), new MatterServerOptions { KeepAliveInterval = TimeSpan.Zero } },
                { nameof(MatterServerOptions.KeepAliveInterval), new MatterServerOptions { KeepAliveInterval = tooLong } },
                { nameof(MatterServerOptions.KeepAliveTimeout), new MatterServerOptions { KeepAliveTimeout = TimeSpan.FromSeconds(-1) } },
                { nameof(MatterServerOptions.KeepAliveTimeout), new MatterServerOptions { KeepAliveTimeout = tooLong } }
            };
        }
    }

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public async Task WhenOptionIsOutOfRange_ThenConnectThrowsArgumentOutOfRangeException(string option, MatterServerOptions options)
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MatterServerController.ConnectAsync(new Uri("ws://127.0.0.1:1/ws"), options));
        Assert.Contains(option, exception.ParamName);
    }

    [Fact]
    public async Task WhenTimeProviderIsNull_ThenConnectThrowsArgumentNullException()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            MatterServerController.ConnectAsync(new Uri("ws://127.0.0.1:1/ws"), new MatterServerOptions { TimeProvider = null! }));
        Assert.Equal(nameof(MatterServerOptions.TimeProvider), exception.ParamName);
    }

    [Fact]
    public async Task WhenConnectingOverUnixSocket_ThenServerInfoIsReceivedExceptOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            // Act & Assert: matterjs-server does not run on Windows, so a socket URL is rejected before connecting
            var exception = await Assert.ThrowsAsync<ArgumentException>(() => MatterServerController.ConnectAsync(new Uri("unix:///tmp/matter.sock")));
            Assert.Contains("ws://host:5580/ws", exception.Message);
            return;
        }

        // Arrange
        await using var server = await FakeMatterServer.StartAsync(useUnixSocket: true);

        // Act
        await using var controller = await MatterServerController.ConnectAsync(server.Url);

        // Assert
        Assert.Equal("unix", server.Url.Scheme);
        Assert.Equal(15, controller.ServerInfo.SchemaVersion);
    }

    [Theory]
    [InlineData("unix://data/matter.sock")] // would otherwise open /matter.sock
    [InlineData("unix:///data/matter.sock?timeout=5")]
    [InlineData("unix:///data/matter.sock#socket")]
    public async Task WhenSocketUrlHasAHostQueryOrFragment_ThenConnectThrowsInsteadOfIgnoringIt(string url)
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => MatterServerController.ConnectAsync(new Uri(url)));
        Assert.Contains(OperatingSystem.IsWindows() ? "ws://host:5580/ws" : "must name the socket by its absolute path", exception.Message);
    }

    [Theory]
    [InlineData(false)] // larger than the maximum message size
    [InlineData(true)] // a binary frame
    public async Task WhenServerInfoFrameIsInvalid_ThenConnectThrowsMatterException(bool sendAsBinary)
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        server.ServerInfoMessageType = sendAsBinary ? WebSocketMessageType.Binary : WebSocketMessageType.Text;
        var options = new MatterServerOptions { MaxMessageSize = sendAsBinary ? 64 * 1024 : 64 };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<MatterException>(() => MatterServerController.ConnectAsync(server.Url, options));
        Assert.IsType<InvalidDataException>(exception.InnerException);
    }

    [Fact]
    public async Task WhenUrlIsRelative_ThenConnectThrowsArgumentException()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => MatterServerController.ConnectAsync(new Uri("matter.sock", UriKind.Relative)));
        Assert.Equal("serverUrl", exception.ParamName);
        Assert.Contains("must be absolute", exception.Message);
    }

    [Fact]
    public async Task WhenUrlSchemeIsUnsupported_ThenConnectThrows()
    {
        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => MatterServerController.ConnectAsync(new Uri("http://localhost:5580/ws")));
    }

    [Fact]
    public async Task WhenDisposedTwice_ThenSecondDisposeCompletes()
    {
        // Arrange
        await using var server = await FakeMatterServer.StartAsync();
        var controller = await MatterServerController.ConnectAsync(server.Url);

        // Act
        await Task.WhenAll(DisposeAsTask(controller), DisposeAsTask(controller)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(controller.Events.Completion.IsCompletedSuccessfully);
    }

    private static Task DisposeAsTask(IAsyncDisposable disposable) => disposable.DisposeAsync().AsTask();
}
