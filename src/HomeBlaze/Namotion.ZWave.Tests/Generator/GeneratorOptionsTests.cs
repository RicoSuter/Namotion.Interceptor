extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator;

namespace Namotion.ZWave.Tests.Generator;

public class GeneratorOptionsTests
{
    private const string Commit = "473703662970725e75fcf8d6f2d226c48dc4f3ba";

    [Fact]
    public void WhenOnlyTheRootIsGiven_ThenNoDeviceIndexIsBuilt()
    {
        // Act
        var parsed = GeneratorOptions.TryParse(["src/HomeBlaze"], out var options);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new GeneratorOptions("src/HomeBlaze", null, null), options);
    }

    [Theory]
    [InlineData("--zwave-js-config", "config", "--zwave-js-commit", Commit)]
    [InlineData("--zwave-js-commit", Commit, "--zwave-js-config", "config")]
    public void WhenTheConfigAndTheCommitAreGiven_ThenBothAreRead(string firstOption, string firstValue, string secondOption, string secondValue)
    {
        // Act
        var parsed = GeneratorOptions.TryParse(["src/HomeBlaze", firstOption, firstValue, secondOption, secondValue], out var options);

        // Assert
        Assert.True(parsed);
        Assert.Equal(new GeneratorOptions("src/HomeBlaze", "config", Commit), options);
    }

    [Theory]
    [InlineData]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config")]
    [InlineData("src/HomeBlaze", "--zwave-js-commit", Commit)]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config", "--zwave-js-config", "config")]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config", "--other", Commit)]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config", "--zwave-js-commit", "4737036")]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config", "--zwave-js-commit", "473703662970725e75fcf8d6f2d226c48dc4f3bg")]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "config", "--zwave-js-commit", "v15.0.0")]
    [InlineData("")]
    [InlineData(" ", "--zwave-js-config", "config", "--zwave-js-commit", Commit)]
    [InlineData("src/HomeBlaze", "--zwave-js-config", "", "--zwave-js-commit", Commit)]
    public void WhenTheArgumentsAreInvalid_ThenParsingFails(params string[] arguments)
    {
        // Act
        var parsed = GeneratorOptions.TryParse(arguments, out var options);

        // Assert
        Assert.False(parsed);
        Assert.Null(options);
    }
}
