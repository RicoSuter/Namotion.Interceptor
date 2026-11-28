using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;

namespace Namotion.ZWave.Tests.CommandClasses;

public class DecoderFuzzTests
{
    private const int Seed = 20261128;
    private const int PayloadsPerCommand = 200;
    private const int UnknownFrameCount = 20_000;
    private const int MaximumPayloadLength = 40;

    [Fact]
    public void WhenDecodingRandomPayloadsOfKnownCommands_ThenDecodingNeverThrowsAndEveryDecodedCommandEncodesStably()
    {
        // Arrange
        var random = new Random(Seed);
        var commands = ZWaveCommandSamples.All;
        var failures = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        // Act
        foreach (var sample in commands)
        {
            for (var index = 0; index < PayloadsPerCommand; index++)
            {
                var frame = CreateFrame(random, sample.CommandClass, sample.Command);
                if (Check(frame, sample.TypeName) is { } failure)
                {
                    failures.TryAdd(sample.TypeName, []);
                    failures[sample.TypeName].Add($"{Convert.ToHexString(frame)}: {failure}");
                }
            }
        }

        // Assert
        Assert.True(commands.Count > 800, $"Only {commands.Count} commands were found.");
        Assert.True(failures.Count == 0, $"{failures.Count} commands failed, with the first failure of each:\n{string.Join("\n", failures.Select(entry => $"{entry.Key} ({entry.Value.Count} frames) {entry.Value[0]}"))}");
    }

    [Fact]
    public void WhenDecodingRandomFramesWithoutADefinition_ThenEachIsAnUnknownCommandThatEncodesBackToTheFrame()
    {
        // Arrange
        var random = new Random(Seed);
        var known = ZWaveCommandSamples.All.Select(sample => (sample.CommandClass, sample.Command)).ToHashSet();
        var failures = new List<string>();

        // Act
        for (var index = 0; index < UnknownFrameCount; index++)
        {
            var commandClass = (byte)random.Next(256);
            var command = (byte)random.Next(256);
            if (known.Contains((commandClass, command)))
            {
                continue;
            }

            var frame = CreateFrame(random, commandClass, command);
            if (CheckUnknown(frame, UnknownCommandReason.Unknown) is { } failure)
            {
                failures.Add($"{Convert.ToHexString(frame)}: {failure}");
            }
        }

        // Assert
        Assert.True(failures.Count == 0, $"{failures.Count} frames failed:\n{string.Join("\n", failures.Take(20))}");
    }

    [Fact]
    public void WhenDecodingFramesShorterThanTwoBytes_ThenEachIsAMalformedUnknownCommand()
    {
        // Arrange
        var frames = Enumerable.Range(0, 256).Select(value => new[] { (byte)value }).Prepend([]);

        // Act
        var failures = frames
            .Select(frame => (Frame: frame, Failure: CheckShort(frame)))
            .Where(result => result.Failure is not null)
            .Select(result => $"{Convert.ToHexString(result.Frame)}: {result.Failure}")
            .ToList();

        // Assert
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static byte[] CreateFrame(Random random, byte commandClass, byte command)
    {
        var frame = new byte[2 + random.Next(MaximumPayloadLength + 1)];
        random.NextBytes(frame);
        frame[0] = commandClass;
        frame[1] = command;
        return frame;
    }

    private static string? Check(byte[] frame, string typeName)
    {
        IZWaveCommand command;
        try
        {
            command = ZWaveCommandDecoder.Decode(frame);
        }
        catch (Exception exception)
        {
            return $"decoding threw {exception.GetType().Name}: {exception.Message}";
        }

        if (command is UnknownCommand)
        {
            return CheckUnknown(frame, UnknownCommandReason.Malformed);
        }

        if (command.GetType().Name != typeName || (byte)command.CommandClass != frame[0] || command.Command != frame[1])
        {
            return $"decoded as {command.GetType().Name} ({command.CommandClass}, 0x{command.Command:X2})";
        }

        var version = ZWaveCommandClasses.GetLatestVersion(command.CommandClass);
        try
        {
            var encoded = command.Encode(version);
            var decodedAgain = ZWaveCommandDecoder.Decode(encoded);
            if (decodedAgain.GetType() != command.GetType())
            {
                return $"the encoded bytes {Convert.ToHexString(encoded)} decode as {decodedAgain.GetType().Name} ({(decodedAgain as UnknownCommand)?.Reason})";
            }

            var encodedAgain = decodedAgain.Encode(version);
            return encoded.AsSpan().SequenceEqual(encodedAgain)
                ? null
                : $"the encoded bytes {Convert.ToHexString(encoded)} encode again as {Convert.ToHexString(encodedAgain)}";
        }
        catch (Exception exception)
        {
            return $"encoding threw {exception.GetType().Name}: {exception.Message}";
        }
    }

    // An undecoded command keeps its bytes, so it is forwarded unchanged.
    private static string? CheckUnknown(byte[] frame, UnknownCommandReason expectedReason)
    {
        try
        {
            if (ZWaveCommandDecoder.Decode(frame) is not UnknownCommand unknown)
            {
                return "decoded as a record";
            }

            if (unknown.Reason != expectedReason)
            {
                return $"the reason is {unknown.Reason}, expected {expectedReason}";
            }

            var encoded = unknown.Encode(1);
            return encoded.AsSpan().SequenceEqual(frame) ? null : $"encodes as {Convert.ToHexString(encoded)}";
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}: {exception.Message}";
        }
    }

    private static string? CheckShort(byte[] frame)
    {
        try
        {
            return ZWaveCommandDecoder.Decode(frame) switch
            {
                UnknownCommand { Reason: UnknownCommandReason.Malformed, Command: 0 } unknown
                    when unknown.Payload.IsEmpty && (byte)unknown.CommandClass == (frame.Length == 0 ? 0 : frame[0]) => null,
                var command => $"decoded as {command}"
            };
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}: {exception.Message}";
        }
    }
}
