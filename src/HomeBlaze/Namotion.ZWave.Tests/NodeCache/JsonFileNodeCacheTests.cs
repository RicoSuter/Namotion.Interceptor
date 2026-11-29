using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave.Tests.NodeCache;

public sealed class JsonFileNodeCacheTests : IDisposable
{
    private const uint HomeId = 0xC0FFEE01;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "zwave-cache-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static ZWaveNetworkSnapshot CreateSnapshot() => new(ZWaveNetworkSnapshot.CurrentFormatVersion,
    [
        new ZWaveNodeSnapshot(20, ZWaveInterviewStage.Complete,
            new ZWaveProtocolInfo(true, false, true, 3, false, true, false, 0x04, 0x10, 0x01),
            [new ZWaveEndpointSnapshot(0, 0x04, 0x10, 0x01,
                [new ZWaveCommandClassSnapshot(ZWaveCommandClassId.SwitchBinary, 1, true, false, true, 1)],
                ["720500860001005A"],
                [ZWaveCommandClassId.Basic])])
    ]);

    [Fact]
    public async Task WhenASnapshotIsSavedAndLoaded_ThenItIsEqual()
    {
        // Arrange
        var cache = new JsonFileNodeCache(_directory);
        var snapshot = CreateSnapshot();

        // Act
        await cache.SaveAsync(HomeId, snapshot, CancellationToken.None);
        var loaded = await cache.LoadAsync(HomeId, CancellationToken.None);

        // Assert
        Assert.NotNull(loaded);
        var node = Assert.Single(loaded.Nodes);
        Assert.Equal(snapshot.Nodes[0].ProtocolInfo, node.ProtocolInfo);
        Assert.Equal(ZWaveInterviewStage.Complete, node.InterviewStage);
        var endpoint = Assert.Single(node.Endpoints);
        Assert.Equal(new ZWaveCommandClassSnapshot(ZWaveCommandClassId.SwitchBinary, 1, true, false, true, 1), Assert.Single(endpoint.CommandClasses));
        Assert.Equal("720500860001005A", Assert.Single(endpoint.CapabilityReports));
        Assert.Equal(ZWaveCommandClassId.Basic, Assert.Single(endpoint.RemovedCommandClasses));
        Assert.True(File.Exists(Path.Combine(_directory, "C0FFEE01.json")));
        Assert.False(File.Exists(Path.Combine(_directory, "C0FFEE01.json.tmp")));
    }

    [Fact]
    public async Task WhenASnapshotIsSaved_ThenTheFileHoldsTheFormatVersionTheEnumsAsNamesAndNoDerivedProperties()
    {
        // Arrange
        var cache = new JsonFileNodeCache(_directory);

        // Act
        await cache.SaveAsync(HomeId, CreateSnapshot(), CancellationToken.None);

        // Assert
        var json = await File.ReadAllTextAsync(Path.Combine(_directory, "C0FFEE01.json"));
        Assert.Contains("\"formatVersion\": 1", json);
        Assert.Contains("\"interviewStage\": \"Complete\"", json);
        Assert.Contains("\"id\": \"SwitchBinary\"", json);
        Assert.Contains("\"interviewRevision\": 1", json);
        Assert.Contains("\"removedCommandClasses\": [\n            \"Basic\"", json.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("canSleep", json);
        Assert.DoesNotContain("C0FFEE01", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WhenNoFileExistsForTheHomeId_ThenLoadReturnsNull()
    {
        // Arrange
        var cache = new JsonFileNodeCache(_directory);

        // Act
        var loaded = await cache.LoadAsync(HomeId, CancellationToken.None);

        // Assert
        Assert.Null(loaded);
    }

    [Fact]
    public async Task WhenTheFileHasAnotherFormatVersion_ThenLoadReturnsNull()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "C0FFEE01.json"), """{ "formatVersion": 99, "nodes": [] }""");
        var cache = new JsonFileNodeCache(_directory);

        // Act
        var loaded = await cache.LoadAsync(HomeId, CancellationToken.None);

        // Assert
        Assert.Null(loaded);
    }

    [Fact]
    public async Task WhenTheFileIsNotJson_ThenLoadThrowsInvalidData()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "C0FFEE01.json"), "not json");
        var cache = new JsonFileNodeCache(_directory);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => cache.LoadAsync(HomeId, CancellationToken.None).AsTask());
        Assert.DoesNotContain("C0FFEE01", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WhenTheFileHasNoNodes_ThenLoadThrowsInvalidData()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "C0FFEE01.json"), """{ "formatVersion": 1 }""");
        var cache = new JsonFileNodeCache(_directory);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.LoadAsync(HomeId, CancellationToken.None).AsTask());
    }

    [Fact]
    public async Task WhenAnEarlierSaveLeftATemporaryFile_ThenTheNextSaveReplacesItAndTheFile()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "C0FFEE01.json.tmp"), "partial");
        await File.WriteAllTextAsync(Path.Combine(_directory, "C0FFEE01.json"), """{ "formatVersion": 1, "nodes": [] }""");
        var cache = new JsonFileNodeCache(_directory);

        // Act
        await cache.SaveAsync(HomeId, CreateSnapshot(), CancellationToken.None);

        // Assert
        Assert.Single((await cache.LoadAsync(HomeId, CancellationToken.None))!.Nodes);
        Assert.False(File.Exists(Path.Combine(_directory, "C0FFEE01.json.tmp")));
    }

    [Fact]
    public void WhenTheDirectoryIsEmpty_ThenTheConstructorThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new JsonFileNodeCache(" "));
    }
}
