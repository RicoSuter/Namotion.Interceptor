extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator;

namespace Namotion.ZWave.Tests.Generator;

public class ZWaveGeneratedCodeTests
{
    private const string RegenerateCommand = "dotnet run --project src/HomeBlaze/Namotion.ZWave.Generator -- src/HomeBlaze";

    [Fact]
    public void WhenRegenerating_ThenTheCheckedInFilesAreUpToDate()
    {
        // Arrange
        var root = Path.Combine(FindSourceDirectory(), "HomeBlaze");

        // Act
        var expected = ZWaveCodeGenerator.Generate();
        var actual = ZWaveCodeGenerator.OutputDirectories
            .SelectMany(directory => Directory.Exists(Path.Combine(root, directory)) ? Directory.GetFiles(Path.Combine(root, directory), "*.g.cs") : [])
            .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'), path => Normalize(File.ReadAllText(path)));

        // Assert
        Assert.True(expected.Keys.Order().SequenceEqual(actual.Keys.Order()), $"The generated file set is out of date. Run: {RegenerateCommand}");
        foreach (var (path, content) in expected)
        {
            Assert.True(Normalize(content) == actual[path], $"{path} is out of date. Run: {RegenerateCommand}");
        }
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindSourceDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Namotion.Interceptor.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The src directory with Namotion.Interceptor.slnx was not found.");
    }
}
