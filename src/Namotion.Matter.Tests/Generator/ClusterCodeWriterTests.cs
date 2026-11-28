using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class ClusterCodeWriterTests
{
    [Fact]
    public Task WhenWritingCluster_ThenCodeMatchesSnapshot()
    {
        // Arrange
        var model = DataModelLoader.Load(DataModelLoaderTests.Source([DataModelLoaderTests.TestCluster]), new GeneratorOverrides());

        // Act
        var files = ClusterCodeWriter.Generate(model);

        // Assert
        Assert.Equal(["DeviceTypes.g.cs", "Globals.g.cs", "Test.g.cs"], files.Keys);
        return Verify(files["Test.g.cs"]);
    }

    [Fact]
    public void WhenWritingDeviceTypes_ThenEachTypeHasAConstantAndAName()
    {
        // Arrange
        const string json = """{"deviceTypes": [{"id": 256, "name": "OnOffLight", "revision": 3, "class": "simple"}]}""";
        var model = DataModelLoader.Load(DataModelSource.Parse(json), new GeneratorOverrides());

        // Act
        var code = ClusterCodeWriter.Generate(model)["DeviceTypes.g.cs"];

        // Assert
        Assert.Contains("public const uint OnOffLight = 0x0100;", code, StringComparison.Ordinal);
        Assert.Contains("OnOffLight => \"OnOffLight\",", code, StringComparison.Ordinal);
    }
}
