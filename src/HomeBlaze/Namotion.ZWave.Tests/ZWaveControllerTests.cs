using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Tests;

public class ZWaveControllerTests
{
    private static readonly TimeSpan TooLongTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1) + TimeSpan.FromMilliseconds(1);

    private static readonly Dictionary<string, (ZWaveControllerOptions Options, string ParameterName, Type ExceptionType)> InvalidOptions = new()
    {
        ["AcknowledgementTimeout is zero"] = (new() { AcknowledgementTimeout = TimeSpan.Zero }, nameof(ZWaveControllerOptions.AcknowledgementTimeout), typeof(ArgumentOutOfRangeException)),
        ["AcknowledgementTimeout is negative"] = (new() { AcknowledgementTimeout = TimeSpan.FromMilliseconds(-1) }, nameof(ZWaveControllerOptions.AcknowledgementTimeout), typeof(ArgumentOutOfRangeException)),
        ["AcknowledgementTimeout exceeds the timer limit"] = (new() { AcknowledgementTimeout = TooLongTimeout }, nameof(ZWaveControllerOptions.AcknowledgementTimeout), typeof(ArgumentOutOfRangeException)),
        ["ResponseTimeout is zero"] = (new() { ResponseTimeout = TimeSpan.Zero }, nameof(ZWaveControllerOptions.ResponseTimeout), typeof(ArgumentOutOfRangeException)),
        ["ResponseTimeout is negative"] = (new() { ResponseTimeout = TimeSpan.FromMilliseconds(-1) }, nameof(ZWaveControllerOptions.ResponseTimeout), typeof(ArgumentOutOfRangeException)),
        ["ResponseTimeout exceeds the timer limit"] = (new() { ResponseTimeout = TooLongTimeout }, nameof(ZWaveControllerOptions.ResponseTimeout), typeof(ArgumentOutOfRangeException)),
        ["FrameDeliveryTimeout is zero"] = (new() { FrameDeliveryTimeout = TimeSpan.Zero }, nameof(ZWaveControllerOptions.FrameDeliveryTimeout), typeof(ArgumentOutOfRangeException)),
        ["FrameDeliveryTimeout is negative"] = (new() { FrameDeliveryTimeout = TimeSpan.FromMilliseconds(-1) }, nameof(ZWaveControllerOptions.FrameDeliveryTimeout), typeof(ArgumentOutOfRangeException)),
        ["FrameDeliveryTimeout exceeds the timer limit"] = (new() { FrameDeliveryTimeout = TooLongTimeout }, nameof(ZWaveControllerOptions.FrameDeliveryTimeout), typeof(ArgumentOutOfRangeException)),
        ["MaximumSendAttempts is 0"] = (new() { MaximumSendAttempts = 0 }, nameof(ZWaveControllerOptions.MaximumSendAttempts), typeof(ArgumentOutOfRangeException)),
        ["MaximumSendAttempts is 11"] = (new() { MaximumSendAttempts = 11 }, nameof(ZWaveControllerOptions.MaximumSendAttempts), typeof(ArgumentOutOfRangeException)),
        ["CallbackTimeout exceeds the timer limit"] = (new() { CallbackTimeout = TooLongTimeout }, nameof(ZWaveControllerOptions.CallbackTimeout), typeof(ArgumentOutOfRangeException)),
        ["ReportTimeout exceeds the timer limit"] = (new() { ReportTimeout = TooLongTimeout }, nameof(ZWaveControllerOptions.ReportTimeout), typeof(ArgumentOutOfRangeException)),
        ["SendToSleepDelay exceeds the timer limit"] = (new() { SendToSleepDelay = TooLongTimeout }, nameof(ZWaveControllerOptions.SendToSleepDelay), typeof(ArgumentOutOfRangeException)),
        ["CallbackTimeout is below 10 s"] = (new() { CallbackTimeout = TimeSpan.FromMilliseconds(9999), SendDataAbortTimeout = TimeSpan.FromMilliseconds(4999) }, nameof(ZWaveControllerOptions.CallbackTimeout), typeof(ArgumentOutOfRangeException)),
        ["SendDataAbortTimeout is below 5 s"] = (new() { CallbackTimeout = TimeSpan.FromSeconds(30), SendDataAbortTimeout = TimeSpan.FromMilliseconds(4999) }, nameof(ZWaveControllerOptions.SendDataAbortTimeout), typeof(ArgumentOutOfRangeException)),
        ["SendDataAbortTimeout exceeds CallbackTimeout - 5 s"] = (new() { CallbackTimeout = TimeSpan.FromSeconds(30), SendDataAbortTimeout = TimeSpan.FromMilliseconds(25001) }, nameof(ZWaveControllerOptions.SendDataAbortTimeout), typeof(ArgumentOutOfRangeException)),
        ["SendDataAbortTimeout equals CallbackTimeout"] = (new() { CallbackTimeout = TimeSpan.FromSeconds(20), SendDataAbortTimeout = TimeSpan.FromSeconds(20) }, nameof(ZWaveControllerOptions.SendDataAbortTimeout), typeof(ArgumentOutOfRangeException)),
        ["SendDataAttempts is 0"] = (new() { SendDataAttempts = 0 }, nameof(ZWaveControllerOptions.SendDataAttempts), typeof(ArgumentOutOfRangeException)),
        ["SendDataAttempts is 6"] = (new() { SendDataAttempts = 6 }, nameof(ZWaveControllerOptions.SendDataAttempts), typeof(ArgumentOutOfRangeException)),
        ["InterviewAttempts is 0"] = (new() { InterviewAttempts = 0 }, nameof(ZWaveControllerOptions.InterviewAttempts), typeof(ArgumentOutOfRangeException)),
        ["InterviewAttempts is 11"] = (new() { InterviewAttempts = 11 }, nameof(ZWaveControllerOptions.InterviewAttempts), typeof(ArgumentOutOfRangeException)),
        ["TimeProvider is null"] = (new() { TimeProvider = null! }, nameof(ZWaveControllerOptions.TimeProvider), typeof(ArgumentNullException))
    };

    public static TheoryData<string> InvalidOptionCases => new(InvalidOptions.Keys);

    [Fact]
    public async Task WhenConnected_ThenTheStartupInformationIsReadAndLoggedWithoutTheHomeId()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        var logger = new RecordingLogger();

        // Act
        await using var controller = await ZWaveController.ConnectAsync(stick, loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal("Z-Wave 4.05", controller.LibraryVersion);
        Assert.Equal(ZWaveLibraryType.StaticController, controller.LibraryType);
        Assert.Equal(0xC0FFEE01u, controller.HomeId);
        Assert.Equal(1, controller.OwnNodeId);
        Assert.Equal("1.2", controller.SerialApiVersion);
        Assert.Equal(0x0086, controller.ManufacturerId);
        Assert.Equal(0x0001, controller.ProductType);
        Assert.Equal(0x005A, controller.ProductId);
        Assert.Equal(
            ZWaveControllerCapabilities.SisPresent | ZWaveControllerCapabilities.WasRealPrimary | ZWaveControllerCapabilities.Suc,
            controller.Capabilities);
        Assert.Equal(new byte[] { 1, 2, 5 }, controller.Nodes.Keys.Order());
        Assert.Contains(logger.Entries, entry => entry is { Level: LogLevel.Information, Message: "Connected to Z-Wave controller Z-Wave 4.05 with node ID 1 and 3 nodes." });
    }

    [Fact]
    public async Task WhenAStartupResponseIsInvalid_ThenConnectFailsAndTheStreamIsClosed()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        stick.SetResponse(FunctionId.GetControllerId, 0xC0);

        // Act & Assert
        await Assert.ThrowsAsync<ZWaveException>(() => ZWaveController.ConnectAsync(stick).WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [Fact]
    public async Task WhenConnectIsCanceledDuringStartup_ThenItThrowsOperationCanceledAndTheStreamIsClosed()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        stick.AcknowledgesFrames = false;
        using var cancellation = new CancellationTokenSource();
        var options = new ZWaveControllerOptions { TimeProvider = new FakeTimeProvider() };
        var connect = ZWaveController.ConnectAsync(stick, options, cancellationToken: cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [Theory]
    [MemberData(nameof(InvalidOptionCases))]
    public async Task WhenAnOptionIsInvalid_ThenConnectThrowsBeforeOpeningTheTransport(string invalidOption)
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        var (options, parameterName, exceptionType) = InvalidOptions[invalidOption];

        // Act
        var exception = await Record.ExceptionAsync(() => ZWaveController.ConnectAsync(stick, options).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType(exceptionType, exception);
        Assert.Equal(parameterName, ((ArgumentException)exception).ParamName);
        Assert.Empty(stick.ReceivedFrames);
    }

    [Fact]
    public async Task WhenTheCallbackAndSendDataAbortTimeoutsAreAtTheirLimits_ThenConnectSucceeds()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        var options = new ZWaveControllerOptions { CallbackTimeout = TimeSpan.FromSeconds(10), SendDataAbortTimeout = TimeSpan.FromSeconds(5) };

        // Act
        await using var controller = await ZWaveController.ConnectAsync(stick, options).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.NotEmpty(controller.Nodes);
    }

    [Fact]
    public async Task WhenTheTransportFailsToOpen_ThenConnectThrowsAConnectionExceptionNamingTheTransport()
    {
        // Arrange
        var failure = new IOException("The port is busy.");
        var transport = new ThrowingTransport(failure);

        // Act
        var exception = await Record.ExceptionAsync(() => ZWaveController.ConnectAsync(transport).WaitAsync(TestTimeouts.Default));

        // Assert
        var connectionException = Assert.IsType<ZWaveConnectionException>(exception);
        Assert.Same(failure, connectionException.InnerException);
        Assert.Contains("the throwing transport", connectionException.Message);
    }

    [Fact]
    public async Task WhenTheLoggerFactoryIsDisposed_ThenConnectThrowsAConnectionExceptionAndLeavesNoStreamOpen()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();

        // Act
        var exception = await Record.ExceptionAsync(() => ZWaveController.ConnectAsync(stick, loggerFactory: new DisposedLoggerFactory()).WaitAsync(TestTimeouts.Default));

        // Assert
        var connectionException = Assert.IsType<ZWaveConnectionException>(exception);
        Assert.IsType<ObjectDisposedException>(connectionException.InnerException);
        Assert.False(stick.HasOpenStream);
    }

    [Fact]
    public async Task WhenTheSerialPortDoesNotExist_ThenConnectThrowsAConnectionExceptionNamingThePort()
    {
        // Arrange
        var transport = new SerialTransport("/dev/namotion-zwave-missing-port");

        // Act
        var exception = await Record.ExceptionAsync(() => ZWaveController.ConnectAsync(transport).WaitAsync(TestTimeouts.Default));

        // Assert
        var connectionException = Assert.IsType<ZWaveConnectionException>(exception);
        Assert.NotNull(connectionException.InnerException);
        Assert.Contains("/dev/namotion-zwave-missing-port", connectionException.Message);
    }

    [Fact]
    public async Task WhenOpeningTheTransportIsCanceled_ThenConnectThrowsOperationCanceled()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var transport = new ThrowingTransport(new OperationCanceledException(cancellation.Token));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ZWaveController.ConnectAsync(transport, cancellationToken: cancellation.Token).WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheTransportThrowsOperationCanceledWithoutTheCallerCanceling_ThenConnectThrowsAConnectionException()
    {
        // Arrange
        var transport = new ThrowingTransport(new OperationCanceledException());

        // Act
        var exception = await Record.ExceptionAsync(() => ZWaveController.ConnectAsync(transport).WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType<ZWaveConnectionException>(exception);
    }

    [Fact]
    public async Task WhenAReportHandlerThrows_ThenTheNextReportsAreStillRaised()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var throwing = true;
        var observed = new ConcurrentQueue<SwitchBinaryCurrentValue>();
        controller.CommandReceived += (_, _) =>
        {
            if (throwing)
            {
                throwing = false;
                throw new InvalidOperationException("The handler failed.");
            }
        };
        controller.CommandReceived += (_, args) => observed.Enqueue(((SwitchBinaryReport)args.Received.Command).CurrentValue);

        // Act
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On });
        simulator.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => observed.Count == 2);
        Assert.Equal(new[] { SwitchBinaryCurrentValue.On, SwitchBinaryCurrentValue.Off }, observed);
    }

    [Fact]
    public async Task WhenTheStickIsUnplugged_ThenCompletionFaults()
    {
        // Arrange
        var stick = FakeZWaveStick.CreateWithController();
        await using var controller = await ZWaveController.ConnectAsync(stick).WaitAsync(TestTimeouts.Default);

        // Act
        stick.Disconnect();

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => controller.Completion.WaitAsync(TestTimeouts.Default));
    }

    private sealed class DisposedLoggerFactory : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => throw new ObjectDisposedException(nameof(ILoggerFactory));

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingTransport(Exception exception) : IZWaveTransport
    {
        public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken) => ValueTask.FromException<Stream>(exception);

        public override string ToString() => "the throwing transport";
    }
}
