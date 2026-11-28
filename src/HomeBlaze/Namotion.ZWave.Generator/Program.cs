using Namotion.ZWave.Generator;
using Namotion.ZWave.Generator.DeviceDatabase;

if (!GeneratorOptions.TryParse(args, out var options))
{
    await Console.Error.WriteLineAsync(GeneratorOptions.Usage);
    return 1;
}

var root = Path.GetFullPath(options.Root);
var files = ZWaveCodeGenerator.Generate();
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

await Console.Out.WriteLineAsync($"Generated {files.Count} files into {root}.");

if (options is { ZWaveJsConfigDirectory: { } configDirectory, ZWaveJsCommit: { } commit })
{
    var index = DeviceIndexBuilder.Build(Path.GetFullPath(configDirectory), "zwave-js " + commit);
    var bytes = DeviceIndexBuilder.Serialize(index);
    var indexPath = Path.Combine(root, "Namotion.ZWave", "DeviceDatabase", "devices.json.gz");
    await File.WriteAllBytesAsync(indexPath, bytes);
    await Console.Out.WriteLineAsync($"Wrote {index.Devices.Count} devices and {index.Manufacturers.Count} manufacturers ({bytes.Length} bytes) to {indexPath}.");
}

return 0;
