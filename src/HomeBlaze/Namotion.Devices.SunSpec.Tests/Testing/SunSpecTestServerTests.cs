using System.Net;
using FluentModbus;

namespace Namotion.Devices.SunSpec.Tests.Testing;

[Collection(SunSpecIntegrationCollection.Name)]
[Trait("Category", "Integration")]
public class SunSpecTestServerTests
{
    [Fact]
    public void WhenReadingTheChain_ThenTheServerReturnsItAndRejectsReadsOutsideIt()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Maker" });
        var expected = chain.Build();
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        using var client = new ModbusTcpClient();
        client.Connect(new IPEndPoint(IPAddress.Loopback, server.Port), ModbusEndianness.BigEndian);

        // Act
        var registers = client.ReadHoldingRegisters<ushort>(1, chain.MarkerAddress, expected.Length).ToArray();

        // Assert
        Assert.Equal(expected, registers);
        Assert.Throws<ModbusException>(() => client.ReadHoldingRegisters<ushort>(1, chain.MarkerAddress, expected.Length + 1));
    }

    [Fact]
    public void WhenRestartedWithoutAChainForAUnit_ThenReadsOfThatUnitAreRejected()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1);
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, chain), (2, chain));
        server.Stop();

        // Act
        server.Start((1, chain));
        using var client = new ModbusTcpClient();
        client.Connect(new IPEndPoint(IPAddress.Loopback, server.Port), ModbusEndianness.BigEndian);

        // Assert
        var expected = chain.Build();
        Assert.Equal(expected, client.ReadHoldingRegisters<ushort>(1, chain.MarkerAddress, expected.Length).ToArray());
        Assert.Throws<ModbusException>(() => client.ReadHoldingRegisters<ushort>(2, chain.MarkerAddress, 2));
    }

    [Fact]
    public void WhenRangeIsAllowed_ThenItIsReadAndLogged()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain().AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge" })));
        server.AllowRange(57600, 57610);
        server.WriteRegisters(57600, [1, 2, 3]);
        using var client = new ModbusTcpClient { ReadTimeout = 1000 };
        client.Connect(new IPEndPoint(IPAddress.Loopback, server.Port), ModbusEndianness.BigEndian);

        // Act
        var values = client.ReadHoldingRegisters<ushort>(1, 57600, 3).ToArray();

        // Assert
        Assert.Equal([1, 2, 3], values);
        Assert.Contains(server.Requests, request => request is { UnitId: 1, Address: 57600, Quantity: 3 });
    }

    [Fact]
    public void WhenRangeIsSilent_ThenTheReadTimesOutWhileOtherConnectionsAreAnswered()
    {
        // Arrange
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(2) };
        server.Start((1, new SunSpecTestChain().AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge" })));
        server.AllowRange(57600, 57610);
        server.SetSilentRange(57600, 57610);
        using var silentClient = new ModbusTcpClient { ReadTimeout = 300 };
        silentClient.Connect(new IPEndPoint(IPAddress.Loopback, server.Port), ModbusEndianness.BigEndian);
        using var otherClient = new ModbusTcpClient { ReadTimeout = 1000 };
        otherClient.Connect(new IPEndPoint(IPAddress.Loopback, server.Port), ModbusEndianness.BigEndian);

        // Act
        var silentRead = Record.Exception(() => silentClient.ReadHoldingRegisters<ushort>(1, 57600, 2));
        var marker = otherClient.ReadHoldingRegisters<ushort>(1, 40000, 2).ToArray();

        // Assert
        Assert.NotNull(silentRead);
        Assert.IsNotType<ModbusException>(silentRead);
        Assert.Contains(server.Requests, request => request is { UnitId: 1, Address: 57600 });
        Assert.Equal([0x5375, 0x6E53], marker);
    }
}
