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
    [InlineData(50000, new[] { 40000, 50000 })]
    [InlineData(0, new[] { 40000, 50000, 0 })]
    public async Task WhenTheMarkerAddressesBeforeTheChainAreRejected_ThenTheChainIsFoundAtTheNextOne(int markerAddress, int[] markerReads)
    {
        // Arrange
        var chain = new SunSpecTestChain(markerAddress).AddModel(1);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.NotNull(result.Chain);
        Assert.Equal(markerAddress, result.Chain.MarkerAddress);
        Assert.Equal(new[] { 1 }, result.Chain.Models.Select(model => model.ModelId));
        Assert.Equal(markerReads.Select(address => (address, 2)), reads.Take(markerReads.Length));
    }

    [Fact]
    public async Task WhenEveryMarkerAddressIsRejected_ThenNoChainIsReturnedAndTheCauseNamesAllAddresses()
    {
        // Arrange
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>(null);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Null(result.AddressWithoutMarker);
        Assert.Equal("no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)", result.MissingCause);
        Assert.Equal([(40000, 2), (50000, 2), (0, 2)], reads);
    }

    [Theory]
    [InlineData((ushort)0, 40000, new[] { 40000 })]
    [InlineData((ushort)0, 50000, new[] { 40000, 50000 })]
    [InlineData((ushort)0xFFFF, 40000, new[] { 40000 })]
    [InlineData((ushort)0xFFFF, 50000, new[] { 40000, 50000 })]
    public async Task WhenAMarkerAddressAnswersAllZerosOrAllOnes_ThenNoLaterAddressIsRead(ushort register, int emptyAddress, int[] expectedReads)
    {
        // Arrange: the addresses before the one answering empty registers are rejected.
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>(address == emptyAddress ? [register, register] : null);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Equal(emptyAddress, result.AddressWithoutMarker);
        Assert.Equal($"no \"SunS\" marker at {emptyAddress}", result.MissingCause);
        Assert.Equal(expectedReads.Select(address => (address, 2)), reads);
    }

    [Theory]
    [InlineData((ushort)0, (ushort)0xFFFF)]
    [InlineData((ushort)0xFFFF, (ushort)0)]
    [InlineData((ushort)0x5375, (ushort)0xFFFF)]
    public async Task WhenAMarkerAddressAnswersMixedEmptyRegisters_ThenTheNextAddressIsRead(ushort first, ushort second)
    {
        // Arrange
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>(address == 40000 ? [first, second] : null);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Null(result.AddressWithoutMarker);
        Assert.Equal([(40000, 2), (50000, 2), (0, 2)], reads);
    }

    [Fact]
    public async Task WhenAMarkerAddressAnswersOtherData_ThenTheChainIsFoundAtTheNextOne()
    {
        // Arrange: 40000 holds another register map, as on a device whose SunSpec chain starts at 50000.
        var reads = new List<(int Address, int Count)>();
        var inner = InMemoryRegisters.CreateReader(new SunSpecTestChain(50000).AddModel(1), reads);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address == 40000 ? Task.FromResult<ushort[]?>([0x1234, 0]) : inner(address, count, cancellationToken);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(50000, result.Chain?.MarkerAddress);
        Assert.Equal(new[] { 1 }, result.Chain!.Models.Select(model => model.ModelId));
        Assert.Equal((50000, 2), reads[0]);
    }

    [Fact]
    public async Task WhenModelsAreRead_ThenEachBodyIsReadTogetherWithTheNextHeader()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Equal([(40000, 2), (40002, 2), (40004, 68), (40072, 52)], reads);
        Assert.Equal(new[] { 1, 103 }, result.Chain!.Models.Select(model => model.ModelId));
        Assert.Equal(40002, result.Chain.Models[0].Address);
        Assert.Equal(66, result.Chain.Models[0].Length);
        Assert.Equal(40002 + 68, result.Chain.Models[1].Address);
        Assert.Equal(52, result.Chain.Models[1].Registers.Length);
    }

    [Fact]
    public async Task WhenABodyIsLongerThan125Registers_ThenTheNextHeaderIsAppendedToItsLastChunk()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1, length: 200);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Equal([(40000, 2), (40002, 2), (40004, 125), (40129, 77)], reads);
        Assert.Equal(202, Assert.Single(result.Chain!.Models).Registers.Length);
    }

    [Theory]
    [InlineData(124)]
    [InlineData(125)]
    public async Task WhenTheLastBodyChunkHasMoreThan123Registers_ThenTheNextHeaderIsReadAlone(int length)
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1, length: length);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.Equal([(40000, 2), (40002, 2), (40004, length), (40004 + length, 2)], reads);
        Assert.Equal(length + 2, Assert.Single(result.Chain!.Models).Registers.Length);
    }

    [Fact]
    public async Task WhenAModelHasLengthZero_ThenTheNextHeaderIsReadAlone()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1, length: 0).AddModel(103);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        Assert.DoesNotContain(reads, read => read.Count == 0);
        Assert.Equal([(40000, 2), (40002, 2), (40004, 2), (40006, 52)], reads);
        Assert.Equal(new[] { 1, 103 }, result.Chain!.Models.Select(model => model.ModelId));
    }

    [Fact]
    public async Task WhenTheDeviceImplementsOnlyTheEndRegister_ThenTheCombinedReadFallsBackAndTheChainEnds()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var endAddress = chain.NextAddress;
        var reads = new List<(int Address, int Count)>();
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken) =>
        {
            reads.Add((address, count));
            return address + count > endAddress + 1 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { 1, 103 }, result.Chain!.Models.Select(model => model.ModelId));
        Assert.Equal(
            [(40000, 2), (40002, 2), (40004, 68), (40072, 52), (40072, 50), (endAddress, 2), (endAddress, 1)],
            reads);
    }

    [Fact]
    public async Task WhenACombinedReadIsRejected_ThenTheRestOfTheChainIsReadWithoutCombining()
    {
        // Arrange: three models starting at 40002, 40006 and 40011, the end model at 40014.
        ushort[] first = [1, 2, 10, 11];
        ushort[] second = [2, 3, 20, 21, 22];
        ushort[] third = [3, 1, 30];
        var chain = new SunSpecTestChain().AddRawModel(first).AddRawModel(second).AddRawModel(third);
        int[] boundaries = [40006, 40011, 40014];
        var rejectedReads = new List<(int Address, int Count)>();
        var reads = new List<(int Address, int Count)>();
        var inner = InMemoryRegisters.CreateReader(chain, reads);
        SunSpecRegisterReader reader = (address, count, cancellationToken) =>
        {
            if (boundaries.Any(boundary => address < boundary && boundary < address + count))
            {
                rejectedReads.Add((address, count));
                return Task.FromResult<ushort[]?>(null);
            }

            return inner(address, count, cancellationToken);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal([(40004, 4)], rejectedReads);
        Assert.Equal(
            [(40000, 2), (40002, 2), (40004, 2), (40006, 2), (40008, 3), (40011, 2), (40013, 1), (40014, 2)],
            reads);
        Assert.Equal(new[] { 1, 2, 3 }, result.Chain!.Models.Select(model => model.ModelId));
        Assert.Equal(first, result.Chain.Models[0].Registers);
        Assert.Equal(second, result.Chain.Models[1].Registers);
        Assert.Equal(third, result.Chain.Models[2].Registers);
    }

    [Fact]
    public async Task WhenModelsAreReadWithCombinedReads_ThenTheirRegistersHoldTheBodyAndNoNextHeader()
    {
        // Arrange
        ushort[] first = [1, 4, 100, 101, 102, 103];
        ushort[] second = [103, 3, 200, 201, 202];
        var chain = new SunSpecTestChain().AddRawModel(first).AddRawModel(second);

        // Act
        var result = await InMemoryRegisters.ReadAsync(chain);

        // Assert
        Assert.Equal(first, result!.Models[0].Registers);
        Assert.Equal(second, result.Models[1].Registers);
    }

    [Fact]
    public async Task WhenTheChainIsWalked_ThenTheAddressesReadAreExactlyThoseOfTheModelWalk()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103, length: 0).AddModel(103, length: 124).AddModel(103, length: 200);
        var reads = new List<(int Address, int Count)>();

        // Act
        var result = await SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None);

        // Assert
        var expected = new HashSet<int> { 40000, 40001 };
        foreach (var model in result.Chain!.Models)
        {
            expected.UnionWith(Enumerable.Range(model.Address, model.Length + 2));
        }

        expected.UnionWith([chain.NextAddress, chain.NextAddress + 1]);
        var actual = reads.SelectMany(read => Enumerable.Range(read.Address, read.Count)).ToList();
        Assert.Equal(expected.Order(), actual.Order());
    }

    [Theory]
    [InlineData(new[] { 40000, 50000, 0 })]
    [InlineData(new[] { 50000 })]
    public async Task WhenNoMarkerAddressHoldsTheMarkerOrZeros_ThenTheCauseNamesAllAddressesWithoutRejection(int[] addressesWithData)
    {
        // Arrange: the other addresses are rejected.
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>(addressesWithData.Contains(address) ? [0x4142, 0x4344] : null);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Null(result.AddressWithoutMarker);
        Assert.Equal("no \"SunS\" marker at 40000, 50000 or 0", result.MissingCause);
        Assert.Equal([(40000, 2), (50000, 2), (0, 2)], reads);
    }

    [Fact]
    public async Task WhenOtherDataPrecedesZeros_ThenTheCauseNamesTheAddressWithZeros()
    {
        // Arrange
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            return Task.FromResult<ushort[]?>(address == 40000 ? [0x4142, 0x4344] : [0, 0]);
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Equal(50000, result.AddressWithoutMarker);
        Assert.Equal("no \"SunS\" marker at 50000", result.MissingCause);
        Assert.Equal([(40000, 2), (50000, 2)], reads);
    }

    [Fact]
    public async Task WhenAMarkerReadFails_ThenTheErrorIsThrownAndNoOtherAddressIsRead()
    {
        // Arrange: a timeout, a busy device or a lost connection throws from the reader.
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            throw new TimeoutException();
        };

        // Act & Assert
        await Assert.ThrowsAsync<TimeoutException>(() => SunSpecChainReader.ReadAsync(reader, CancellationToken.None));
        Assert.Equal([(40000, 2)], reads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50000)]
    public async Task WhenAChainAtAnotherMarkerAddressRunsPastTheMaximumSpan_ThenTheChainIsMalformedWithoutReadingItsBody(int markerAddress)
    {
        // Arrange: the model ends 9999 registers past the marker, so the header after it would end 10001 past it.
        var chain = new SunSpecTestChain(markerAddress).AddRawModel([64950, 9995]);
        var reads = new List<(int Address, int Count)>();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => SunSpecChainReader.ReadAsync(InMemoryRegisters.CreateReader(chain, reads), CancellationToken.None));
        Assert.Contains("more than 10000 registers past the marker", exception.Message);
        Assert.Equal([(markerAddress, 2), (markerAddress + 2, 2)], reads.SkipWhile(read => read.Address != markerAddress));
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
        Assert.Equal(9996, Assert.Single(result.Chain!.Models).Registers.Length);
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
        Assert.Equal(40071, reads.Max(read => read.Address + read.Count - 1));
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
        Assert.Equal(302, Assert.Single(result.Chain!.Models).Registers.Length);
        Assert.All(reads, read => Assert.InRange(read.Count, 1, 125));

        var chunks = reads.Where(read => read.Address is >= 40004 and < 40306).ToList();
        Assert.True(chunks.Count > 1);
        var nextAddress = 40004;
        foreach (var chunk in chunks)
        {
            Assert.Equal(nextAddress, chunk.Address);
            nextAddress += chunk.Count;
        }

        // The last chunk carries the header of the next model.
        Assert.Equal(40306, nextAddress);
    }

    [Fact]
    public async Task WhenAMarkerReplyDoesNotFit_ThenTheCauseNamesTheAddressAndNoOtherAddressIsRead()
    {
        // Arrange: the unit reader turns a reply with the wrong byte count, function code or unit into this exception.
        var reads = new List<(int Address, int Count)>();
        SunSpecRegisterReader reader = (address, count, _) =>
        {
            reads.Add((address, count));
            throw new InvalidDataException("The Modbus reply came from unit 3 instead of unit 1.");
        };

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Equal(40000, result.AddressWithoutMarker);
        Assert.Equal("a reply that does not fit at 40000", result.MissingCause);
        Assert.Contains("unit 3", result.ReplyError?.Message);
        Assert.Equal([(40000, 2)], reads);
    }

    [Fact]
    public async Task WhenAMarkerProbeReturnsTheWrongRegisterCount_ThenNoChainIsReturnedAndNoOtherAddressIsRead()
    {
        // Arrange
        var reads = new List<(int Address, int Count)>();
        var inner = InMemoryRegisters.CreateReader(new SunSpecTestChain(50000).AddModel(1), reads);
        SunSpecRegisterReader reader = async (address, count, cancellationToken)
            => address == 40000 ? [0x5375] : await inner(address, count, cancellationToken);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(result.Chain);
        Assert.Equal(40000, result.AddressWithoutMarker);
        Assert.Equal("a reply that does not fit at 40000", result.MissingCause);
        Assert.Empty(reads);
    }

    [Fact]
    public async Task WhenEndModelHasNoLengthRegister_ThenTheChainEndsNormally()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1).AddModel(103);
        var endAddress = chain.NextAddress;
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address + count > endAddress + 1 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

        // Act
        var result = await SunSpecChainReader.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(new[] { 1, 103 }, result.Chain!.Models.Select(model => model.ModelId));
    }

    [Fact]
    public async Task WhenEndModelHeaderAndIdReadsAreRejected_ThenTheChainIsMalformed()
    {
        // Arrange
        var chain = new SunSpecTestChain().AddModel(1);
        var endAddress = chain.NextAddress;
        var inner = InMemoryRegisters.CreateReader(chain);
        SunSpecRegisterReader reader = (address, count, cancellationToken)
            => address + count > endAddress ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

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
            => address <= 40070 && address + count > 40070 && count > 1 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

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
            => address <= 40070 && address + count > 40070 ? Task.FromResult<ushort[]?>(null) : inner(address, count, cancellationToken);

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
