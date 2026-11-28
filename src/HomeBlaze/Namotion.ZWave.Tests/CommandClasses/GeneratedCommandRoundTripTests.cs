extern alias ZWaveGenerator;

using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;
using ZWaveGenerator::Namotion.ZWave.Generator.Model;

namespace Namotion.ZWave.Tests.CommandClasses;

public class GeneratedCommandRoundTripTests
{
    [Fact]
    public void WhenGenerating_ThenEveryCommandHasASample()
    {
        // Act
        var commandCount = ZWaveDefinitions.LoadCommandClasses().Sum(commandClass => commandClass.Commands.Count);

        // Assert
        Assert.Equal(commandCount, ZWaveCommandSamples.All.Count);
    }

    [Fact]
    public void WhenDecodingAndEncodingEverySample_ThenTheBytesRoundTripForEveryVersion()
    {
        // Act
        var failures = ZWaveCommandSamples.All.SelectMany(Check).ToList();

        // Assert
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IEnumerable<string> Check(ZWaveCommandSample sample)
    {
        byte[] frame = [sample.CommandClass, sample.Command, .. sample.Payload];
        var decoded = ZWaveCommandDecoder.Decode(frame);
        if (decoded.GetType().Name != sample.TypeName)
        {
            yield return $"{sample.TypeName}: decoded as {decoded.GetType().Name} ({(decoded as UnknownCommand)?.Reason}).";
            yield break;
        }

        if (!decoded.Encode(sample.LatestVersion).AsSpan().SequenceEqual(frame))
        {
            yield return $"{sample.TypeName}: encoding for version {sample.LatestVersion} gives {Convert.ToHexString(decoded.Encode(sample.LatestVersion))}, expected {Convert.ToHexString(frame)}.";
        }

        for (var version = sample.MinimumVersion; version < sample.LatestVersion; version++)
        {
            var encoded = decoded.Encode(version);
            var again = ZWaveCommandDecoder.Decode(encoded);
            if (again.GetType().Name != sample.TypeName || !again.Encode(version).AsSpan().SequenceEqual(encoded))
            {
                yield return $"{sample.TypeName}: version {version} ({Convert.ToHexString(encoded)}) does not round-trip.";
            }
        }
    }
}
