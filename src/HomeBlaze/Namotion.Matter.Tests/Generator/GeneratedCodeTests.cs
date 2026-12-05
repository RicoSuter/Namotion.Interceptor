using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class GeneratedCodeTests
{
    [Fact]
    public void WhenRegenerating_ThenCheckedInFilesAreUpToDate()
    {
        // Arrange
        var directory = Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Matter", "Clusters");

        // Act
        var outdated = GeneratedFiles.FindOutdated(directory, MatterCodeGenerator.Generate());

        // Assert
        Assert.True(outdated.Count == 0, $"Out of date: {string.Join(", ", outdated)}. Run: {MatterCodeGenerator.RegenerateCommand}");
    }
}
