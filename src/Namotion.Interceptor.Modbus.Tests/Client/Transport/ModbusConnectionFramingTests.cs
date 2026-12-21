using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Client.Transport;
using Namotion.Interceptor.Modbus.Tests.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Client.Transport;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public class ModbusConnectionFramingTests
{
    private static Task<ModbusConnection> ConnectAsync(ScriptedModbusServer server, TimeSpan? requestTimeout = null)
        => ModbusConnection.ConnectAsync("127.0.0.1", server.Port, requestTimeout ?? TimeSpan.FromSeconds(5), TimeProvider.System, CancellationToken.None);

    private static Task<ReadOnlyMemory<byte>> ReadOneRegisterAsync(ModbusConnection connection)
        => connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None).AsTask();

    [Fact]
    public async Task WhenReading_ThenTheRequestIsAModbusTcpReadWithANewTransactionIdEachTime()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
            [ScriptedModbusServer.Frame(ScriptedModbusServer.GetTransactionId(request), request[6], request[7], 0x02, 0x00, 0x07)]);
        using var connection = await ConnectAsync(server);

        // Act
        await connection.ReadAsync(3, ModbusAddressSpace.InputRegister, 0x1234, 1, CancellationToken.None);
        await connection.ReadAsync(3, ModbusAddressSpace.InputRegister, 0x1234, 1, CancellationToken.None);

        // Assert
        var requests = server.Requests.ToArray();
        Assert.Equal(new byte[] { 0x00, 0x00, 0x00, 0x06, 0x03, 0x04, 0x12, 0x34, 0x00, 0x01 }, requests[0][2..]);
        Assert.Equal((ushort)(ScriptedModbusServer.GetTransactionId(requests[0]) + 1), ScriptedModbusServer.GetTransactionId(requests[1]));
    }

    [Fact]
    public async Task WhenALateReplyToAnEarlierRequestArrivesFirst_ThenItIsSkippedAndTheMatchingReplyIsReturned()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
        {
            var transactionId = ScriptedModbusServer.GetTransactionId(request);
            return
            [
                ScriptedModbusServer.Frame((ushort)(transactionId - 1), 1, 0x03, 0x04, 0x53, 0x75, 0x6E, 0x53),
                ScriptedModbusServer.Frame(transactionId, 1, 0x03, 0x02, 0x00, 0x07)
            ];
        });
        using var connection = await ConnectAsync(server);

        // Act
        var first = (await ReadOneRegisterAsync(connection)).ToArray();
        var second = (await ReadOneRegisterAsync(connection)).ToArray();

        // Assert
        Assert.Equal(new byte[] { 0x00, 0x07 }, first);
        Assert.Equal(new byte[] { 0x00, 0x07 }, second);
    }

    [Fact]
    public async Task WhenOnlyRepliesWithOtherTransactionIdsArrive_ThenTheReadTimesOut()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
            [ScriptedModbusServer.Frame((ushort)(ScriptedModbusServer.GetTransactionId(request) + 100), 1, 0x03, 0x02, 0x00, 0x07)]);
        using var connection = await ConnectAsync(server, TimeSpan.FromMilliseconds(300));

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => ReadOneRegisterAsync(connection));
    }

    [Fact]
    public async Task WhenAReplyArrivesInPieces_ThenItIsReassembled()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
        {
            var frame = ScriptedModbusServer.Frame(ScriptedModbusServer.GetTransactionId(request), 1, 0x03, 0x04, 0x01, 0x02, 0x03, 0x04);
            return [frame[..3], frame[3..8], frame[8..]];
        });
        using var connection = await ConnectAsync(server);

        // Act
        var data = (await connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 2, CancellationToken.None)).ToArray();

        // Assert
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, data);
    }

    [Theory]
    [InlineData(new byte[] { 0x03, 0x04, 0x00, 0x07, 0x00, 0x08 }, (byte)1)]
    [InlineData(new byte[] { 0x04, 0x02, 0x00, 0x07 }, (byte)1)]
    [InlineData(new byte[] { 0x03, 0x02, 0x00, 0x07 }, (byte)2)]
    [InlineData(new byte[] { 0x03, 0x02, 0x00 }, (byte)1)]
    public async Task WhenTheMatchingReplyDoesNotFitTheRequest_ThenProtocolExceptionIsThrownAndTheConnectionStaysUsable(byte[] pdu, byte unitId)
    {
        // Arrange
        var isFirst = true;
        await using var server = new ScriptedModbusServer(request =>
        {
            var transactionId = ScriptedModbusServer.GetTransactionId(request);
            var frame = isFirst
                ? ScriptedModbusServer.Frame(transactionId, unitId, pdu)
                : ScriptedModbusServer.Frame(transactionId, 1, 0x03, 0x02, 0x00, 0x09);
            isFirst = false;
            return [frame];
        });
        using var connection = await ConnectAsync(server);

        // Act
        var exception = await Record.ExceptionAsync(() => ReadOneRegisterAsync(connection));
        var afterwards = (await ReadOneRegisterAsync(connection)).ToArray();

        // Assert
        Assert.IsType<ModbusProtocolException>(exception);
        Assert.Equal(new byte[] { 0x00, 0x09 }, afterwards);
    }

    [Fact]
    public async Task WhenAFrameCannotBeDelimited_ThenTheConnectionIsLost()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
            [[request[0], request[1], 0x00, 0x00, 0x00, 0x01, 0x01]]);
        using var connection = await ConnectAsync(server);

        // Act
        var exception = await Record.ExceptionAsync(() => ReadOneRegisterAsync(connection));
        var afterwards = await Record.ExceptionAsync(() => ReadOneRegisterAsync(connection));

        // Assert
        Assert.IsType<IOException>(exception);
        Assert.NotNull(afterwards);
        Assert.IsNotType<ModbusProtocolException>(afterwards);
    }

    [Fact]
    public async Task WhenCoilsAreRead_ThenTheByteCountIsTheNumberOfBitsRoundedUpToBytes()
    {
        // Arrange
        await using var server = new ScriptedModbusServer(request =>
            [ScriptedModbusServer.Frame(ScriptedModbusServer.GetTransactionId(request), 1, 0x01, 0x02, 0xFF, 0x01)]);
        using var connection = await ConnectAsync(server);

        // Act
        var data = (await connection.ReadAsync(1, ModbusAddressSpace.Coil, 0, 9, CancellationToken.None)).ToArray();

        // Assert
        Assert.Equal(new byte[] { 0xFF, 0x01 }, data);
    }
}
