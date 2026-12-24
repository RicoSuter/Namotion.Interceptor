using System.Net.Sockets;
using System.Reflection;
using Namotion.Interceptor.Modbus.Client;

namespace Namotion.Devices.SunSpec.Tests;

public class SunSpecConnectionFailureTests
{
    private static Exception CreateError(string error) => error switch
    {
        "refused" => new SocketException((int)SocketError.ConnectionRefused),
        "reset" => new IOException("Unable to read data from the transport connection.", new SocketException((int)SocketError.ConnectionReset)),
        "unreachable" => new SocketException((int)SocketError.HostUnreachable),
        "unresolved" => new SocketException((int)SocketError.HostNotFound),
        "closed" => new EndOfStreamException(),
        "timeout" => new TimeoutException("The Modbus request did not complete.", new OperationCanceledException()),
        "malformed" => new IOException("The Modbus device sent a malformed frame.", new InvalidDataException("The Modbus device sent a malformed frame.")),
        _ => new InvalidOperationException("Something else failed.")
    };

    // The constructor is internal to the Modbus library, which answers a request with this exception.
    private static ModbusResponseException CreateResponseException(int exceptionCode)
        => (ModbusResponseException)Activator.CreateInstance(
            typeof(ModbusResponseException), BindingFlags.Instance | BindingFlags.NonPublic, binder: null, [exceptionCode, "The device is busy."], culture: null)!;

    [Theory]
    [InlineData("refused", "Connection refused: the device may accept only one Modbus TCP client")]
    [InlineData("reset", "The device closed the connection")]
    [InlineData("closed", "The device closed the connection")]
    [InlineData("timeout", "The device stopped answering")]
    [InlineData("malformed", "The device answered with a reply that does not fit")]
    [InlineData("unreachable", "The device cannot be reached")]
    [InlineData("unresolved", "The device cannot be reached")]
    [InlineData("none", "The device cannot be reached")]
    public void WhenAConnectionFailureBacksOff_ThenTheStatusNamesItsCause(string error, string expectedCause)
    {
        // Act
        var cause = SunSpecConnectionFailure.GetConnectionFailureCause(error == "none" ? null : CreateError(error));

        // Assert
        Assert.Equal(expectedCause, cause);
    }

    [Fact]
    public void WhenTheCauseIsAModbusExceptionResponse_ThenItNamesTheExceptionCode()
    {
        // Arrange
        var exception = new InvalidOperationException("The connect failed.", CreateResponseException(6));

        // Act
        var cause = SunSpecConnectionFailure.GetConnectionFailureCause(exception);

        // Assert
        Assert.Equal("The device answered with Modbus exception 6", cause);
    }

    [Fact]
    public void WhenTheCauseIsUnclassified_ThenItIsTheExceptionMessage()
    {
        // Act
        var cause = SunSpecConnectionFailure.GetConnectionFailureCause(CreateError("other"));

        // Assert
        Assert.Equal("Something else failed.", cause);
    }

    [Theory]
    [InlineData("NoData", "refused", "The device delivered no data for 60 seconds")]
    [InlineData("NoData", "none", "The device delivered no data for 60 seconds")]
    [InlineData("Unreachable", "refused", "Connection refused: the device may accept only one Modbus TCP client")]
    public void WhenTheReconnectDelayGrows_ThenTheStatusNamesWhy(string restart, string error, string expectedCause)
    {
        // Arrange
        var valueExpiry = TimeSpan.FromSeconds(60);

        // Act
        var cause = SunSpecConnectionFailure.GetBackOffCause(
            Enum.Parse<SunSpecDevice.SourceRestart>(restart), error == "none" ? null : CreateError(error), valueExpiry);

        // Assert
        Assert.Equal(expectedCause, cause);
    }
}
