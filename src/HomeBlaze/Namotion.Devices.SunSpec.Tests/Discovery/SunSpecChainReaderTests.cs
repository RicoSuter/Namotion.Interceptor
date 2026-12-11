using Namotion.Devices.SunSpec.Discovery;
using Namotion.Devices.SunSpec.Tests.Testing;

namespace Namotion.Devices.SunSpec.Tests.Discovery;

public class SunSpecChainReaderTests
{
    [Fact]
    public async Task WhenMarkerIsAt40000_ThenTheChainIsRead()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);

        // Act
        var result = await InMemoryRegisters.ReadAsync(chain);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(40000, result.MarkerAddress);
        Assert.Equal(new[] { 1, 103 }, result.Models.Select(model => model.ModelId));
        Assert.Equal(40002, result.Models[0].Address);
        Assert.Equal(66, result.Models[0].Length);
        Assert.Equal(40002 + 68, result.Models[1].Address);
        Assert.Equal(52, result.Models[1].Registers.Length);
    }

    [Theory]
    [InlineData(50000)]
    [InlineData(0)]
    public async Task WhenMarkerIsOnlyAt50000Or0_ThenNoChainIsReturnedAndOnly40000IsRead(int markerAddress)
    {
        // Arrange
        var chain = new SunSpecTestChain(markerAddress).AddModel(1);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Null(result);
        Assert.Equal([(40000, 2)], reads);
    }

    [Fact]
    public async Task WhenNoMarkerExists_ThenNoChainIsReturned()
    {
        // Arrange
        SunSpecRegisterReader reader = (_, _, _) => Task.FromResult<ushort[]?>(null);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task WhenMarkerAddressHoldsZeros_ThenNoOtherAddressIsRead()
    {
        // Arrange
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>([0, 0]);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result);
        Assert.Equal([(40000, 2)], reads);
    }

    [Fact]
    public async Task WhenAModelEndsTooFarPastTheMarker_ThenTheChainIsMalformedWithoutReadingItsBody()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddRawModel([64950, 10000]);
        var reads = new List<(int Address, int Count)>();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None));
        Assert.Contains("more than 10000 registers past the marker", exception.Message);
        Assert.Equal([(40000, 2), (40002, 2)], reads);
    }

    [Fact]
    public async Task WhenTheHeaderAfterAModelEndsExactlyAtTheMaximumSpan_ThenTheChainIsReadBelow50000()
    {
        // Arrange: the model starts at 40002 and ends at 49998, so the end model header at 49998 and 49999 ends exactly
        // 10000 registers past the marker.
        var registers = new ushort[9996];
        registers[0] = 64950;
        registers[1] = 9994;
        var chain = new SunSpecTestChain().AddRawModel(registers);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Equal(9996, Assert.Single(result!.Models).Registers.Length);
        Assert.Equal(50000, reads.Max(read => read.Address + read.Count));
    }

    [Fact]
    public async Task WhenTheHeaderAfterAModelWouldReach50000_ThenTheChainIsMalformedWithoutReadingItsBody()
    {
        // Arrange: the model ends at 49999, so the header after it would read 50000.
        var registers = new ushort[9997];
        registers[0] = 64950;
        registers[1] = 9995;
        var chain = new SunSpecTestChain().AddRawModel(registers);
        var reads = new List<(int Address, int Count)>();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None));
        Assert.Contains("more than 10000 registers past the marker", exception.Message);
        Assert.Equal([(40000, 2), (40002, 2)], reads);
    }

    [Fact]
    public async Task WhenAModelHasIdZero_ThenTheWalkStopsThere()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddRawModel(new ushort[4]);
        var reads = new List<(int Address, int Count)>();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None));
        Assert.Equal(40070, reads.Max(read => read.Address));
    }

    [Fact]
    public async Task WhenModelIsLongerThanOneRequest_ThenItIsReadInChunks()
    {
        // Arrange
        var registers = new ushort[302];
        registers[0] = 64950;
        registers[1] = 300;
        var chain = new SunSpecTestChain().AddRawModel(registers);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Equal(302, Assert.Single(result!.Models).Registers.Length);
        Assert.All(reads, read => Assert.InRange(read.Count, 1, 125));

        var chunks = reads.Where(read => read.Address is >= 40004 and < 40304).ToList();
        Assert.True(chunks.Count > 1);
        var nextAddress = 40004;
        foreach (var chunk in chunks)
        {
            Assert.Equal(nextAddress, chunk.Address);
            nextAddress += chunk.Count;
        }

        Assert.Equal(40304, nextAddress);
    }

    [Fact]
    public async Task WhenAMarkerProbeReturnsTheWrongRegisterCount_ThenNoChainIsReturned()
    {
        // Arrange
        var inner = InMemoryRegisters.CreateReader(new SunSpecTestChain().AddModel(1));
        SunSpecRegisterReader reader = async (address, count, cancellationToken)
            => address == 40000 ? [0x5375] : await inner(address, count, cancellationToken);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task WhenEndModelHasNoLengthRegister_ThenTheChainEndsNormally()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var endAddress = chain.NextAddress;
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address == endAddress && count == 2 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { 1, 103 }, result!.Models.Select(model => model.ModelId));
    }

    [Fact]
    public async Task WhenEndModelHeaderAndIdReadsAreRejected_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1);
        var endAddress = chain.NextAddress;
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address == endAddress ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(reader, CancellationToken.None));
    }

    [Fact]
    public async Task WhenHeaderReadIsRejectedButTheIdIsNoEndModel_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address == 40070 && count == 2 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(reader, CancellationToken.None));
    }

    [Fact]
    public async Task WhenChainHasTooManyModels_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain();
        for (var index = 0; index <= SunSpecChainReader.MaximumModelCount; index++)
        {
            chain.AddRawModel([64950, 0]);
        }

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => InMemoryRegisters.ReadAsync(chain));
    }

    [Fact]
    public async Task WhenAReadInsideTheChainIsRejected_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address == 40070 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(reader, CancellationToken.None));
    }

    [Fact]
    public async Task WhenAReadReturnsTheWrongRegisterCount_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1);
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = async (address, count, cancellationToken)
            => address == 40002 ? [1] : await inner(address, count, cancellationToken);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(reader, CancellationToken.None));
    }
}
