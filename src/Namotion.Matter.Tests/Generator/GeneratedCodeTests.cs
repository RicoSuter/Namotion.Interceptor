using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class GeneratedCodeTests
{
    [Fact]
    public void WhenRegenerating_ThenCheckedInFilesAreUpToDate()
    {
        // Arrange
        var directory = Path.Combine(SourceTree.Root, "Namotion.Matter", "Clusters");

        // Act
        var expected = MatterCodeGenerator.Generate();
        var actual = Directory.GetFiles(directory, "*.g.cs").ToDictionary(path => Path.GetFileName(path), path => Normalize(File.ReadAllText(path)));

        // Assert
        Assert.True(expected.Keys.Order().SequenceEqual(actual.Keys.Order()), $"The generated file set is out of date. Run: {MatterCodeGenerator.RegenerateCommand}");
        foreach (var (fileName, content) in expected)
        {
            Assert.True(Normalize(content) == actual[fileName], $"{fileName} is out of date. Run: {MatterCodeGenerator.RegenerateCommand}");
        }
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
