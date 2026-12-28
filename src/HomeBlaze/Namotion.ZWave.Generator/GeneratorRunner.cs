using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.Generator.DeviceDatabase;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Runs the generator: generates the code and, with the zwave-js options, the device index, then writes all files.
/// </summary>
internal static class GeneratorRunner
{
    /// <summary>
    /// Generates everything first and writes only when nothing failed, so a bad input never leaves a partly updated tree.
    /// </summary>
    /// <returns>0 on success; 1 for bad arguments or a failure, which is written to <paramref name="error"/> as one line.</returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
    {
        if (!GeneratorOptions.TryParse(arguments, out var options))
        {
            await error.WriteLineAsync(GeneratorOptions.Usage);
            return 1;
        }

        try
        {
            var root = Path.GetFullPath(options.Root);
            var files = ZWaveCodeGenerator.Generate();
            (ZWaveDeviceIndex Index, byte[] Bytes)? deviceIndex = options is { ZWaveJsConfigDirectory: { } configDirectory, ZWaveJsCommit: { } commit }
                ? BuildIndex(configDirectory, commit)
                : null;

            await WriteCodeAsync(root, files);
            await output.WriteLineAsync($"Generated {files.Count} files into {root}.");
            if (deviceIndex is var (index, indexBytes))
            {
                var indexPath = Path.Combine(root, "Namotion.ZWave", "DeviceDatabase", "devices.json.gz");
                Directory.CreateDirectory(Path.GetDirectoryName(indexPath)!);
                await File.WriteAllBytesAsync(indexPath, indexBytes);
                await output.WriteLineAsync($"Wrote {index.Devices.Count} devices and {index.Manufacturers.Count} manufacturers ({indexBytes.Length} bytes) to {indexPath}.");
            }

            return 0;
        }
        // IOException also covers a missing directory or file.
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync("Generation failed: " + exception.Message.ReplaceLineEndings(" "));
            return 1;
        }
    }

    private static (ZWaveDeviceIndex Index, byte[] Bytes) BuildIndex(string configDirectory, string commit)
    {
        var index = DeviceIndexBuilder.Build(configDirectory, DeviceIndexBuilder.ZWaveJsSourcePrefix + commit);
        return (index, DeviceIndexBuilder.Serialize(index));
    }

    private static async Task WriteCodeAsync(string root, IReadOnlyDictionary<string, string> files)
    {
        foreach (var directory in ZWaveCodeGenerator.OutputDirectories)
        {
            var fullDirectory = Path.Combine(root, directory);
            Directory.CreateDirectory(fullDirectory);
            foreach (var stalePath in Directory.EnumerateFiles(fullDirectory, "*.g.cs")
                         .Where(path => !files.ContainsKey(Path.GetRelativePath(root, path).Replace('\\', '/')))
                         .ToArray())
            {
                File.Delete(stalePath);
            }
        }

        foreach (var (path, content) in files)
        {
            await File.WriteAllTextAsync(Path.Combine(root, path), content);
        }
    }
}
