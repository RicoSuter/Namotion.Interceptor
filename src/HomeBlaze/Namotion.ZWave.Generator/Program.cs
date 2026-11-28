using Namotion.ZWave.Generator;

if (args.Length != 1)
{
    await Console.Error.WriteLineAsync("Usage: Namotion.ZWave.Generator <src/HomeBlaze directory>");
    return 1;
}

var root = Path.GetFullPath(args[0]);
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
return 0;
