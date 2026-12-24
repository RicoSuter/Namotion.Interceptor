extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator;

namespace Namotion.ZWave.Tests.Generator;

public sealed class GeneratorRunnerTests : IDisposable
{
    private const string Commit = "473703662970725e75fcf8d6f2d226c48dc4f3ba";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "zwave-generator-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly string _config;

    public GeneratorRunnerTests()
    {
        _root = Path.Combine(_directory, "root");
        _config = Path.Combine(_directory, "config");
        Directory.CreateDirectory(_root);
        Write("manufacturers.json", """{ "0x0086": "AEON Labs" }""");
        Write("devices/0x0086/stick.json", """
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "ZW090", "description": "Z-Stick",
                "devices": [{ "productType": "0x0001", "productId": "0x005a" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" }
            }
            """);
    }

    [Fact]
    public async Task WhenTheConfigIsValid_ThenTheCodeAndTheIndexAreWritten()
    {
        // Arrange
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exitCode = await GeneratorRunner.RunAsync([_root, "--zwave-js-config", _config, "--zwave-js-commit", Commit], output, error);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Empty(error.ToString());
        Assert.True(File.Exists(Path.Combine(_root, "Namotion.ZWave", "DeviceDatabase", "devices.json.gz")));
        Assert.NotEmpty(Directory.EnumerateFiles(_root, "*.g.cs", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("devices/0x0086/broken.json", """{ "manufacturerId": "0x0086" }""", "broken.json")]
    [InlineData("manufacturers.json", """{ "0x0086": "AEON Labs", "0x86": "Again" }""", "manufacturers.json")]
    public async Task WhenTheConfigIsInvalid_ThenNothingIsWrittenAndOneLineNamesTheProblem(string path, string content, string expected)
    {
        // Arrange
        Write(path, content);
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exitCode = await GeneratorRunner.RunAsync([_root, "--zwave-js-config", _config, "--zwave-js-commit", Commit], output, error);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains(expected, Assert.Single(error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public async Task WhenTheConfigDirectoryDoesNotExist_ThenNothingIsWrittenAndOneLineNamesTheProblem()
    {
        // Arrange
        var missing = Path.Combine(_directory, "missing");
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exitCode = await GeneratorRunner.RunAsync([_root, "--zwave-js-config", missing, "--zwave-js-commit", Commit], output, error);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("missing", Assert.Single(error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void Write(string path, string content)
    {
        var fullPath = Path.Combine(_config, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
