extern alias ZWaveProbeApp;

using ZWaveProbeApp::Namotion.ZWave.Probe;

namespace Namotion.ZWave.Tests.Probe;

public class ZWaveProbeArgumentsTests
{
    [Fact]
    public void WhenTheArgumentsAreValid_ThenTheOptionsHoldThem()
    {
        // Act
        var isValid = ZWaveProbeArguments.TryParse(["--port", "/dev/ttyACM0", "--interview", "20,9", "--cache", "cache", "--listen", "30", "--trace"], out var options, out var trace, out var error);

        // Assert
        Assert.True(isValid, error);
        Assert.Equal("/dev/ttyACM0", options!.Port);
        Assert.Equal(new byte[] { 9, 20 }, options.InterviewNodeIds.Order());
        Assert.Equal("cache", options.CacheDirectory);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ListenTime);
        Assert.True(trace);
    }

    [Fact]
    public void WhenOnlyThePortIsGiven_ThenNoNodeIsInterviewed()
    {
        // Act
        var isValid = ZWaveProbeArguments.TryParse(["--port", "/dev/ttyACM0"], out var options, out _, out _);

        // Assert
        Assert.True(isValid);
        Assert.Empty(options!.InterviewNodeIds);
        Assert.Null(options.CacheDirectory);
    }

    [Theory]
    [InlineData("--port", "/dev/ttyACM0", "--set", "1")]
    [InlineData("--port", "/dev/ttyACM0", "--interview", "0")]
    [InlineData("--port", "/dev/ttyACM0", "--interview", "233")]
    [InlineData("--port", "/dev/ttyACM0", "--interview", "20,x")]
    [InlineData("--port", "/dev/ttyACM0", "--listen", "0")]
    [InlineData("--port", "/dev/ttyACM0", "--interview")]
    [InlineData("--interview", "20")]
    public void WhenAnArgumentIsInvalid_ThenParsingFails(params string[] arguments)
    {
        // Act
        var isValid = ZWaveProbeArguments.TryParse(arguments, out var options, out _, out var error);

        // Assert
        Assert.False(isValid);
        Assert.Null(options);
        Assert.NotNull(error);
    }
}
