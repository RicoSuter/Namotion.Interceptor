using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.SerialApi;

public class SerialApiDriverCallbackTests
{
    [Fact]
    public async Task WhenTheNodeInformationAnswersRequestNodeInfo_ThenItIsTheCallbackAndIsAlsoDelivered()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.RequestNodeInfo, 0x01);
        await using var driver = await stick.StartDriverAsync();

        // Act
        var request = driver.SendCallbackRequestAsync(FunctionId.RequestNodeInfo, new byte[] { 0x14 }, SerialApiCallback.NodeInfo(0x14), immediate: false, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, 0x84, 0x14, 0x04, 0x04, 0x10, 0x01, 0x25);
        var callback = await request.WaitAsync(TestTimeouts.Default);
        var delivered = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0x14 }, stick.ReceivedDataFrames[0].Payload);
        Assert.Equal(FunctionId.ApplicationUpdate, callback!.Value.Function);
        Assert.Equal(callback.Value.Payload, delivered.Payload);
    }

    [Fact]
    public async Task WhenTheNodeInformationOfAnotherNodeArrives_ThenItIsDeliveredButIsNoCallback()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.RequestNodeInfo, 0x01);
        await using var driver = await stick.StartDriverAsync();
        var request = driver.SendCallbackRequestAsync(FunctionId.RequestNodeInfo, new byte[] { 0x14 }, SerialApiCallback.NodeInfo(0x14), immediate: false, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, 0x84, 0x09, 0x03, 0x04, 0x10, 0x01);
        var delivered = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var completedByOther = request.IsCompleted;
        stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, 0x81, 0x00, 0x00);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0x09, delivered.Payload[1]);
        Assert.False(completedByOther);
        Assert.Equal(0x81, callback!.Value.Payload[0]);
    }

    [Fact]
    public async Task WhenAnUnexpectedRequestFrameOfAnotherFunctionArrives_ThenItIsLoggedAndNotDelivered()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync(logger: logger);

        // Act
        stick.SendFrame(FrameType.Request, 0x0A, 0x00);
        stick.SendFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, 0x00, 0x14, 0x02, 0x20, 0x02);
        var delivered = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(FunctionId.ApplicationCommandHandler, delivered.Function);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message == "Received an unexpected callback of function 0x0A.");
    }
}
