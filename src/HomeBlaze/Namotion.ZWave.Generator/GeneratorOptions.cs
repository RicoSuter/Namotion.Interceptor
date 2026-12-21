using System.Diagnostics.CodeAnalysis;

namespace Namotion.ZWave.Generator;

/// <summary>
/// The command line of the generator: the src/HomeBlaze directory, and optionally the config directory of a zwave-js
/// checkout with the commit it is at, to also build the device index.
/// </summary>
internal sealed record GeneratorOptions(string Root, string? ZWaveJsConfigDirectory, string? ZWaveJsCommit)
{
    public const string Usage = "Usage: Namotion.ZWave.Generator <src/HomeBlaze directory> [--zwave-js-config <zwave-js/packages/config/config> --zwave-js-commit <40 hexadecimal characters>]";

    private const string ConfigOption = "--zwave-js-config";
    private const string CommitOption = "--zwave-js-commit";
    private const int CommitLength = 40;

    /// <summary>
    /// Parses the arguments: the root first, then both options or neither, in any order, each with its value. The root
    /// and the config directory must not be empty or whitespace, and the commit must be 40 hexadecimal characters.
    /// </summary>
    public static bool TryParse(IReadOnlyList<string> arguments, [NotNullWhen(true)] out GeneratorOptions? options)
    {
        options = null;
        if (arguments.Count is not (1 or 5))
        {
            return false;
        }

        string? configDirectory = null;
        string? commit = null;
        for (var index = 1; index < arguments.Count; index += 2)
        {
            switch (arguments[index])
            {
                case ConfigOption when configDirectory is null:
                    configDirectory = arguments[index + 1];
                    break;
                case CommitOption when commit is null:
                    commit = arguments[index + 1];
                    break;
                default:
                    return false;
            }
        }

        if (commit is not null && (commit.Length != CommitLength || !commit.All(char.IsAsciiHexDigit)))
        {
            return false;
        }

        // Path.GetFullPath throws for an empty path instead of naming the argument.
        if (string.IsNullOrWhiteSpace(arguments[0]) || (configDirectory is not null && string.IsNullOrWhiteSpace(configDirectory)))
        {
            return false;
        }

        options = new GeneratorOptions(arguments[0], configDirectory, commit);
        return true;
    }
}
