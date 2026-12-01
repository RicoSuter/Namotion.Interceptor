extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Tests.Generator;

public class OpaqueCommandTests
{
    /// <summary>
    /// The commands generated with their raw payload. A change to this list after a definition update needs a review:
    /// a newly opaque command loses its typed members.
    /// </summary>
    [Fact]
    public Task WhenGenerating_ThenTheOpaqueCommandsAreTheReviewedOnes()
    {
        // Act
        var opaque = ZWaveDefinitions.LoadCommandClasses()
            .SelectMany(commandClass => commandClass.Commands
                .Where(command => command.IsOpaque)
                .Select(command => $"{commandClass.XmlName} {command.XmlName}: {command.OpaqueReason}"));

        // Assert
        return Verify(string.Join('\n', opaque));
    }
}
