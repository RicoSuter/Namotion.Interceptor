using System.Text.Json;
using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class MatterJsModelVersionTests
{
    [Fact]
    public void WhenComparingWithIntegrationPackages_ThenExportIsFromTheOnlyModelVersionTheServerRuns()
    {
        // Arrange: the integration tests' package-lock.json pins the matter.js that matterjs-server runs
        var packageLock = Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Matter.Testing", "Integration", "node", "package-lock.json");
        using var document = JsonDocument.Parse(File.ReadAllText(packageLock));
        var packages = document.RootElement.GetProperty("packages");
        var serverModelVersion = packages.GetProperty("node_modules/@matter/model").GetProperty("version").GetString();
        var nestedModels = packages.EnumerateObject()
            .Select(package => package.Name)
            .Where(name => name.EndsWith("/node_modules/@matter/model", StringComparison.Ordinal))
            .ToArray();

        // Act
        var exportModelVersion = DataModelLoader.LoadBuiltInSource().ModelVersion;
        var notice = File.ReadAllText(Path.Combine(GeneratedFiles.SourceDirectory, "HomeBlaze", "Namotion.Matter.Generator", "DataModel", "NOTICE"));

        // Assert
        Assert.True(serverModelVersion == exportModelVersion,
            $"The export is from @matter/model {exportModelVersion}, the integration tests run {serverModelVersion}. Refresh it as the README of Namotion.Matter describes.");
        Assert.Contains($"@matter/model {exportModelVersion},", notice, StringComparison.Ordinal);
        Assert.True(nestedModels.Length == 0,
            $"A package installs its own @matter/model ({string.Join(", ", nestedModels)}), which may differ from the version the export comes from.");
    }
}
