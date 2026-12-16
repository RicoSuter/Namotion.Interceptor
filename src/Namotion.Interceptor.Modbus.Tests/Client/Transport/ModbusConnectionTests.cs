using System.Net;
using System.Net.Sockets;
using FluentModbus;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Client.Transport;
using Namotion.Interceptor.Modbus.Tests.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Client.Transport;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public class ModbusConnectionTests
{
    private static Task<ModbusConnection> ConnectAsync(ModbusTestServer server, TimeSpan? requestTimeout = null)
        => ModbusConnection.ConnectAsync("127.0.0.1", server.Port, requestTimeout ?? TimeSpan.FromSeconds(5), TimeProvider.System, CancellationToken.None);

    [Fact]
    public async Task WhenReadingEachSpace_ThenWireBytesAreReturned()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<short>(10, -2);
        server.SetInputRegister<ushort>(10, 0xABCD);
        server.SetCoil(3, true);
        server.SetDiscreteInput(1, true);
        using var connection = await ConnectAsync(server);

        // Act
        var holding = (await connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 10, 1, CancellationToken.None)).ToArray();
        var input = (await connection.ReadAsync(1, ModbusAddressSpace.InputRegister, 10, 1, CancellationToken.None)).ToArray();
        var coils = (await connection.ReadAsync(1, ModbusAddressSpace.Coil, 0, 8, CancellationToken.None)).ToArray();
        var discreteInputs = (await connection.ReadAsync(1, ModbusAddressSpace.DiscreteInput, 0, 4, CancellationToken.None)).ToArray();

        // Assert
        Assert.Equal(new byte[] { 0xFF, 0xFE }, holding);
        Assert.Equal(new byte[] { 0xAB, 0xCD }, input);
        Assert.Equal(new byte[] { 0x08 }, coils);
        Assert.Equal(new byte[] { 0x02 }, discreteInputs);
    }

    [Fact]
    public async Task WhenDeviceRejectsAddress_ThenResponseExceptionIsThrownAndConnectionStaysUsable()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.RejectAddress(ModbusAddressSpace.HoldingRegister, 5);
        server.SetHoldingRegister<short>(0, 7);
        using var connection = await ConnectAsync(server);

        // Act
        var exception = await Assert.ThrowsAsync<ModbusResponseException>(() =>
            connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 4, 2, CancellationToken.None));
        var afterwards = (await connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None)).ToArray();

        // Assert
        Assert.Equal(2, exception.ExceptionCode);
        Assert.Equal(new byte[] { 0x00, 0x07 }, afterwards);
    }

    [Theory]
    [InlineData(ModbusExceptionCode.IllegalFunction, true)]
    [InlineData(ModbusExceptionCode.IllegalDataAddress, true)]
    [InlineData(ModbusExceptionCode.IllegalDataValue, true)]
    [InlineData(ModbusExceptionCode.ServerDeviceFailure, false)]
    [InlineData(ModbusExceptionCode.ServerDeviceBusy, false)]
    [InlineData(ModbusExceptionCode.GatewayTargetDeviceFailedToRespond, false)]
    public async Task WhenDeviceAnswersWithExceptionCode_ThenResponseExceptionCarriesTheCode(
        ModbusExceptionCode exceptionCode, bool isPermanentRejection)
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.RejectAddress(ModbusAddressSpace.HoldingRegister, 5, exceptionCode: exceptionCode);
        using var connection = await ConnectAsync(server);

        // Act
        var exception = await Assert.ThrowsAsync<ModbusResponseException>(() =>
            connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 5, 1, CancellationToken.None));

        // Assert
        Assert.Equal((int)exceptionCode, exception.ExceptionCode);
        Assert.Equal(isPermanentRejection, exception.IsPermanentRejection);
    }

    [Fact]
    public async Task WhenUnitDoesNotAnswer_ThenTimeoutExceptionIsThrown()
    {
        // Arrange
        using var server = new ModbusTestServer(1);
        server.Start();
        using var connection = await ConnectAsync(server, TimeSpan.FromMilliseconds(300));

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() =>
            connection.ReadAsync(9, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None));
    }

    [Fact]
    public async Task WhenCallerCancels_ThenOperationCanceledExceptionIsThrown()
    {
        // Arrange
        using var server = new ModbusTestServer(1);
        server.Start();
        using var connection = await ConnectAsync(server, TimeSpan.FromSeconds(30));
        using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connection.ReadAsync(9, ModbusAddressSpace.HoldingRegister, 0, 1, cancellationTokenSource.Token));
    }

    [Fact]
    public async Task WhenResponseHasInvalidProtocolIdentifier_ThenItIsNotReportedAsDeviceRejection()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var release = new TaskCompletionSource();
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var request = new byte[12];
            await stream.ReadExactlyAsync(request);

            // Echoed transaction ID, protocol ID 1 instead of 0, length 5, unit, function 3, 2 bytes, value 7.
            await stream.WriteAsync(new byte[] { request[0], request[1], 0x00, 0x01, 0x00, 0x05, request[6], 0x03, 0x02, 0x00, 0x07 });
            await release.Task;
        });
        using var connection = await ModbusConnection.ConnectAsync("127.0.0.1", port, TimeSpan.FromSeconds(5), TimeProvider.System, CancellationToken.None);

        try
        {
            // Act
            var exception = await Record.ExceptionAsync(() =>
                connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None));

            // Assert
            Assert.NotNull(exception);
            Assert.IsNotType<ModbusResponseException>(exception);
            Assert.IsNotType<TimeoutException>(exception);
        }
        finally
        {
            release.TrySetResult();
            await serverTask;
        }
    }

    [Fact]
    public async Task WhenServerStops_ThenReadFailsWithConnectionError()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        using var connection = await ConnectAsync(server, TimeSpan.FromSeconds(2));
        server.Stop();

        // Act
        var exception = await ReadUntilFailureAsync(connection, TimeSpan.FromSeconds(10));

        // Assert
        Assert.NotNull(exception);
        Assert.IsNotType<ModbusResponseException>(exception);
    }

    // The server closes its client sockets asynchronously, so a read issued right after Stop can still be answered.
    private static async Task<Exception?> ReadUntilFailureAsync(ModbusConnection connection, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var exception = await Record.ExceptionAsync(() =>
                connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None));
            if (exception is not null)
            {
                return exception;
            }
        }

        return null;
    }

    [Fact]
    public async Task WhenReadingRepeatedly_ThenEveryReadSucceeds()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        using var connection = await ConnectAsync(server);
        var values = new List<int>();

        // Act
        for (var index = 0; index < 50; index++)
        {
            server.SetHoldingRegister<ushort>(0, (ushort)index);
            var bytes = await connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None);
            values.Add((bytes.Span[0] << 8) | bytes.Span[1]);
        }

        // Assert
        Assert.Equal(Enumerable.Range(0, 50), values);
    }

    [Fact]
    public async Task WhenDisposedDuringRead_ThenReadFailsWithTheConnectionError()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource();
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await client.GetStream().ReadExactlyAsync(new byte[12]);
            requestReceived.SetResult();
            await release.Task;
        });
        var connection = await ModbusConnection.ConnectAsync("127.0.0.1", port, TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);

        try
        {
            var readTask = connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None);
            await requestReceived.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Act
            connection.Dispose();
            var exception = await Record.ExceptionAsync(() => readTask);

            // Assert
            // The connection error depends on the platform (IOException on Windows, FluentModbus's "connection
            // closed" InvalidOperationException on Linux, or the stream's ObjectDisposedException when the read had
            // not started yet), but it must never be a disposed CancellationTokenSource masking it.
            Assert.NotNull(exception);
            Assert.IsNotType<ModbusResponseException>(exception);
            Assert.False(
                exception is ObjectDisposedException disposedException &&
                disposedException.ObjectName is not ("System.Net.Sockets.NetworkStream" or "System.Net.Sockets.Socket"),
                exception.ToString());
        }
        finally
        {
            release.TrySetResult();
            await serverTask;
        }
    }

    [Fact]
    public async Task WhenReadIsAlreadyInProgress_ThenASecondReadThrows()
    {
        // Arrange
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var requestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource();
        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var request = new byte[12];
            await stream.ReadExactlyAsync(request);
            requestReceived.SetResult();
            await release.Task;

            // Echoed transaction ID, protocol ID 0, length 5, unit, function 3, 2 bytes, value 7.
            await stream.WriteAsync(new byte[] { request[0], request[1], 0x00, 0x00, 0x00, 0x05, request[6], 0x03, 0x02, 0x00, 0x07 });
        });
        using var connection = await ModbusConnection.ConnectAsync("127.0.0.1", port, TimeSpan.FromSeconds(30), TimeProvider.System, CancellationToken.None);

        try
        {
            var firstRead = connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None);
            await requestReceived.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Act
            var secondRead = connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None);
            var secondReadCompletedImmediately = secondRead.IsCompleted;
            var exception = await Record.ExceptionAsync(() => secondRead);
            release.TrySetResult();
            var firstValue = (await firstRead.WaitAsync(TimeSpan.FromSeconds(10))).ToArray();

            // Assert
            Assert.True(secondReadCompletedImmediately);
            Assert.IsType<InvalidOperationException>(exception);
            Assert.Equal(new byte[] { 0x00, 0x07 }, firstValue);
        }
        finally
        {
            release.TrySetResult();
            await serverTask;
        }
    }

    [Fact]
    public async Task WhenDisposed_ThenReadThrowsObjectDisposedException()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var connection = await ConnectAsync(server);
        connection.Dispose();

        // Act & Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None));
    }
}
