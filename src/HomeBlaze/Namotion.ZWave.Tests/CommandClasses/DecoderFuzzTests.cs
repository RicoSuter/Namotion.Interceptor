using System.Reflection;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class DecoderFuzzTests
{
    private const int PayloadsPerCommand = 200;
    private const int MaximumPayloadLength = 40;

    [Fact]
    public void WhenDecodingRandomPayloads_ThenDecodingNeverThrowsAndEveryDecodedCommandEncodesStably()
    {
        // Arrange
        var random = new Random(20261128);
        var decoders = GetDecoders();
        var failures = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        // Act
        foreach (var (name, decode) in decoders)
        {
            for (var index = 0; index < PayloadsPerCommand; index++)
            {
                var payload = new byte[random.Next(MaximumPayloadLength + 1)];
                random.NextBytes(payload);
                if (Check(decode, payload) is { } failure)
                {
                    failures.TryAdd(name, []);
                    failures[name].Add($"{Convert.ToHexString(payload)}: {failure}");
                }
            }
        }

        // Assert
        Assert.True(decoders.Count > 800, $"Only {decoders.Count} command types were found.");
        Assert.True(failures.Count == 0, $"{failures.Count} command types failed, with the first failure of each:\n{string.Join("\n", failures.Select(entry => $"{entry.Key} ({entry.Value.Count} payloads) {entry.Value[0]}"))}");
    }

    private static string? Check(Func<byte[], IZWaveCommand?> decode, byte[] payload)
    {
        IZWaveCommand? command;
        try
        {
            command = decode(payload);
        }
        catch (Exception exception)
        {
            return $"decoding threw {exception.GetType().Name}: {exception.Message}";
        }

        if (command is null)
        {
            return null;
        }

        var version = ZWaveCommandClasses.GetLatestVersion(command.CommandClass);
        try
        {
            var encoded = command.Encode(version);
            var decodedAgain = decode(encoded[2..]);
            if (decodedAgain is null)
            {
                return $"the encoded bytes {Convert.ToHexString(encoded)} do not decode";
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

    // The decoder that maps a command class and command to its record type does not exist yet, so the records are found by reflection.
    private static List<(string Name, Func<byte[], IZWaveCommand?> Decode)> GetDecoders()
    {
        var decodeMethod = typeof(DecoderFuzzTests).GetMethod(nameof(Decode), BindingFlags.NonPublic | BindingFlags.Static)!;
        return typeof(IZWaveCommand).Assembly.GetTypes()
            .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IZWaveCommand<>) && contract.GetGenericArguments()[0] == type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (type.Name, decodeMethod.MakeGenericMethod(type).CreateDelegate<Func<byte[], IZWaveCommand?>>()))
            .ToList();
    }

    private static IZWaveCommand? Decode<TCommand>(byte[] payload)
        where TCommand : class, IZWaveCommand<TCommand>
        => TCommand.TryDecode(payload, out var command) ? command : null;
}
