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
    public void WhenWritingDeviceTypes_ThenEachTypeHasAConstant()
    {
        // Arrange
        const string json = """{"deviceTypes": [{"id": 256, "name": "OnOffLight", "revision": 3}]}""";
        var model = DataModelLoader.Load(DataModelSource.Parse(json), new GeneratorOverrides());

        // Act
        var code = ClusterCodeWriter.Generate(model)["DeviceTypes.g.cs"];

        // Assert
        Assert.Contains("public const uint OnOffLight = 0x0100;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenBitRangeReachesBit63_ThenMaskCoversEveryBitOfTheRange()
    {
        // Arrange
        var cluster = DataModelLoaderTests.TestCluster
            .Replace("""{"from": 0, "to": 0, "name": "Fast",""", """{"from": 0, "to": 63, "name": "All",""", StringComparison.Ordinal)
            .Replace("""{"from": 1, "to": 2, "name": "Speed",""", """{"from": 4, "to": 63, "name": "Upper",""", StringComparison.Ordinal)
            .Replace("\"base\": \"map8\"", "\"base\": \"map64\"", StringComparison.Ordinal);
        var model = DataModelLoader.Load(DataModelLoaderTests.Source([cluster]), new GeneratorOverrides());

        // Act
        var code = ClusterCodeWriter.Generate(model)["Test.g.cs"];

        // Assert
        Assert.Contains("public enum OptionsBitmap : ulong", code, StringComparison.Ordinal);
        Assert.Contains("All = 0xFFFFFFFFFFFFFFFFul << 0,", code, StringComparison.Ordinal);
        Assert.Contains("Upper = 0xFFFFFFFFFFFFFFFul << 4,", code, StringComparison.Ordinal);
    }
}
