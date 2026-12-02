using System.Reflection;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.CommandClasses.Generated;

namespace Namotion.ZWave.Tests.CommandClasses;

public class DecoderFuzzTests
{
    private const int Seed = 20261128;
    private const int PayloadsPerCommand = 200;
    private const int UnknownFrameCount = 20_000;
    private const int MaximumPayloadLength = 40;
    private const int EncapsulationFrameCount = 20_000;

    [Fact]
    public void WhenDecodingTruncatedSamplesAndRandomPayloadsOfKnownCommands_ThenNothingThrowsAndEveryDecodedCommandEncodesStably()
    {
        // Arrange
        var random = new Random(Seed);
        var failures = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        // Act
        foreach (var sample in ZWaveCommandSamples.All)
        {
            var frames = Enumerable.Range(0, sample.Payload.Length + 1)
                .Select(length => (byte[])[sample.CommandClass, sample.Command, .. sample.Payload.AsSpan(0, length)])
                .Concat(Enumerable.Range(0, PayloadsPerCommand)
                    .Select(_ => CreateFrame(random, sample.CommandClass, (byte)(sample.Command | (random.Next(256) & ~sample.CommandMask)))));
            foreach (var frame in frames)
            {
                if (Check(frame, sample.TypeName) is { } failure)
                {
                    failures.TryAdd(sample.TypeName, []);
                    failures[sample.TypeName].Add($"{Convert.ToHexString(frame)}: {failure}");
                }
            }
        }

        // Assert
        Assert.True(failures.Count == 0, $"{failures.Count} commands failed, with the first failure of each:\n{string.Join("\n", failures.Select(entry => $"{entry.Key} ({entry.Value.Count} frames) {entry.Value[0]}"))}");
    }

    [Fact]
    public void WhenDecodingRandomFramesWithoutADefinition_ThenEachIsAnUnknownCommandThatEncodesBackToTheFrame()
    {
        // Arrange
        var random = new Random(Seed);
        var failures = new List<string>();

        // Act
        for (var index = 0; index < UnknownFrameCount; index++)
        {
            var commandClass = (byte)random.Next(256);
            var command = (byte)random.Next(256);
            if (ZWaveCommandSamples.All.Any(sample => sample.Matches(commandClass, command)))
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
    public void WhenDecodingFramesShorterThanTwoBytes_ThenEachIsAMalformedUnknownCommandThatEncodesWithTheCommandZero()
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

    [Fact]
    public void WhenDecodingRandomAndMutatedNestedEncapsulations_ThenDecodingNeverThrowsAndEveryResultHasACommand()
    {
        // Arrange
        var random = new Random(Seed);
        var failures = new List<string>();

        // Act
        for (var index = 0; index < EncapsulationFrameCount; index++)
        {
            var frame = CreateEncapsulatedFrame(random, random.Next(4));
            if (random.Next(2) == 0)
            {
                Mutate(random, frame);
            }

            if (CheckEncapsulation(frame) is { } failure)
            {
                failures.Add($"{Convert.ToHexString(frame)}: {failure}");
            }
        }

        // Assert
        Assert.True(failures.Count == 0, $"{failures.Count} frames failed:\n{string.Join("\n", failures.Take(20))}");
    }

    private static byte[] CreateEncapsulatedFrame(Random random, int depth)
    {
        if (depth == 0)
        {
            return CreateFrame(random, (byte)random.Next(256), (byte)random.Next(256));
        }

        var inner = CreateEncapsulatedFrame(random, depth - 1);
        byte[] frame;
        switch (random.Next(5))
        {
            case 0:
                frame = [0x56, 0x01, .. inner, 0, 0];
                if (random.Next(4) != 0)
                {
                    var crc = Crc16.Compute(frame.AsSpan(0, frame.Length - 2));
                    frame[^2] = (byte)(crc >> 8);
                    frame[^1] = (byte)crc;
                }

                return frame;
            case 1:
                return [0x60, 0x0D, (byte)random.Next(256), (byte)random.Next(256), .. inner];
            case 2:
                return random.Next(3) switch
                {
                    0 => [0x8F, 0x01, 0],
                    1 => [0x8F, 0x01, 1, (byte)inner.Length, .. inner],
                    _ => [0x8F, 0x01, 2, (byte)inner.Length, .. inner, .. CreateLengthPrefixed(CreateEncapsulatedFrame(random, depth - 1))]
                };
            case 3:
                return [0x60, 0x06, (byte)random.Next(256), .. inner];
            default:
                return [0x6C, 0x01, (byte)random.Next(256), (byte)inner.Length, .. inner];
        }
    }

    private static byte[] CreateLengthPrefixed(byte[] command) => [(byte)command.Length, .. command];

    private static void Mutate(Random random, byte[] frame)
    {
        for (var count = random.Next(1, 4); count > 0 && frame.Length > 0; count--)
        {
            frame[random.Next(frame.Length)] = (byte)random.Next(256);
        }
    }

    private static string? CheckEncapsulation(byte[] frame)
    {
        try
        {
            var received = ZWaveEncapsulation.Decode(frame);
            return received.Length == 0 || received.Any(entry => entry.Command is null) ? "no command was returned" : null;
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}: {exception.Message}";
        }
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
            if (!command.Equals(ZWaveCommandDecoder.Decode(frame[0], frame[1], frame.AsSpan(2))))
            {
                return "decoding the command class, the command and the payload separately gives another command";
            }
        }
        catch (Exception exception)
        {
            return $"decoding threw {exception.GetType().Name}: {exception.Message}";
        }

        if (ReadEveryMember(command) is { } memberFailure)
        {
            return memberFailure;
        }

        if (command is UnknownCommand)
        {
            return CheckUnknown(frame, UnknownCommandReason.Malformed);
        }

        if (command.GetType().Name != typeName || (byte)command.CommandClass != frame[0] || command.Command != frame[1])
        {
            return $"decoded as {command.GetType().Name} ({command.CommandClass}, 0x{command.Command:X2})";
        }

        // The encoded bytes, not the frame, must survive another round trip: a truncated sized parameter decodes as null
        // and encodes with size 0, so the frame itself may encode differently (IZWaveCommand<TSelf>.TryDecode).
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

    // UnknownCommand.Create makes such a frame malformed, whatever reason it is given.
    private static string? CheckShort(byte[] frame)
    {
        try
        {
            var commandClass = frame.Length == 0 ? (byte)0 : frame[0];
            foreach (var command in new IZWaveCommand[] { ZWaveCommandDecoder.Decode(frame), UnknownCommand.Create(frame, UnknownCommandReason.Unknown) })
            {
                var isMalformed = command is UnknownCommand { Reason: UnknownCommandReason.Malformed, Command: 0 } unknown
                    && unknown.Payload.IsEmpty && (byte)unknown.CommandClass == commandClass;
                if (!isMalformed || !command.Encode(1).AsSpan().SequenceEqual(new byte[] { commandClass, 0x00 }))
                {
                    return $"decoded as {command}";
                }
            }

            return null;
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}: {exception.Message}";
        }
    }

    private static string? ReadEveryMember(IZWaveCommand command)
    {
        var type = command.GetType();
        try
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                _ = property.GetValue(command);
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var parameters = method.GetParameters();
                if (method.Name.StartsWith("GetSupported", StringComparison.Ordinal) && parameters.Length == 0)
                {
                    _ = method.Invoke(command, null);
                }
            }

            if (command is CentralSceneSupportedReport report)
            {
                for (var scene = -1; scene <= 256; scene++)
                {
                    _ = report.GetSupportedKeyAttributes(scene);
                }
            }

            return null;
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException { InnerException: { } innerException } ? innerException : exception;
            return $"{inner.GetType().Name}: {inner.Message}";
        }
    }

}
