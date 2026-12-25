using System.Text.Json;
using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class MatterJsModelVersionTests
{
    [Fact]
    public void WhenComparingWithIntegrationPackages_ThenExportIsFromTheModelVersionTheServerRuns()
    {
        // Arrange: the integration tests' package-lock.json pins the matter.js that matterjs-server runs
        var packageLock = Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Matter.Testing", "Integration", "node", "package-lock.json");
        using var document = JsonDocument.Parse(File.ReadAllText(packageLock));
        var serverModelVersion = document.RootElement.GetProperty("packages").GetProperty("node_modules/@matter/model").GetProperty("version").GetString();

        // Act
        var exportModelVersion = DataModelLoader.LoadBuiltInSource().ModelVersion;
        var notice = File.ReadAllText(Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Matter.Generator", "DataModel", "NOTICE"));

        // Assert
        Assert.True(serverModelVersion == exportModelVersion,
            $"The export is from @matter/model {exportModelVersion}, the integration tests run {serverModelVersion}. Refresh it as the README of Namotion.Matter describes.");
        Assert.Contains($"@matter/model {exportModelVersion},", notice, StringComparison.Ordinal);
    }
}
