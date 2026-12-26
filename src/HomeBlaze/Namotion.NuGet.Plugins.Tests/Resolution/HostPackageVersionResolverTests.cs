using NuGet.Versioning;
using Xunit;
using Namotion.NuGet.Plugins.Resolution;

namespace Namotion.NuGet.Plugins.Tests.Resolution;

public class HostPackageVersionResolverTests
{
    [Fact]
    public void WhenPluginsHaveIncompatibleRanges_ThenReturnsConflict()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["SharedLib"] =
            [
                ("PluginA", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("PluginB", VersionRange.Parse("[3.0.0, )"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Equal("SharedLib", Assert.Single(conflicts).PackageName);
    }

    [Fact]
    public void WhenMultiplePackagesWithMixedCompatibility_ThenReportsAllConflicts()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["LibA"] =
            [
                ("P1", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("P2", VersionRange.Parse("[1.5.0, 2.0.0)"))
            ],
            ["LibB"] =
            [
                ("P1", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("P2", VersionRange.Parse("[3.0.0, )"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Equal("LibB", Assert.Single(conflicts).PackageName);
    }

    [Fact]
    public void WhenTwoPluginsHaveCompatibleRanges_ThenResolvesSuccessfully()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["SharedLib"] =
            [
                ("PluginA", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("PluginB", VersionRange.Parse("[1.2.0, 2.0.0)"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Empty(conflicts);
    }

    [Fact]
    public void WhenTwoPluginsHaveIncompatibleRanges_ThenReturnsConflict()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["SharedLib"] =
            [
                ("PluginA", VersionRange.Parse("[2.0.0, 3.0.0)")),
                ("PluginB", VersionRange.Parse("[1.0.0, 2.0.0)"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Equal("SharedLib", Assert.Single(conflicts).PackageName);
    }

    [Fact]
    public void WhenThreePluginsAndThirdConflicts_ThenReportsConflict()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["SharedLib"] =
            [
                ("PluginA", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("PluginB", VersionRange.Parse("[1.5.0, 2.0.0)")),
                ("PluginC", VersionRange.Parse("[3.0.0, 4.0.0)"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Single(conflicts);
    }

    [Fact]
    public void WhenSinglePluginRequiresPackage_ThenNoConflict()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["SharedLib"] = [("PluginA", VersionRange.Parse("[1.0.0, )"))]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Empty(conflicts);
    }

    [Fact]
    public void WhenMultiplePackagesWithMixedResults_ThenReportsOnlyConflicting()
    {
        // Arrange
        var requirements = new Dictionary<string, List<(string PluginName, VersionRange Range)>>
        {
            ["Compatible"] =
            [
                ("PluginA", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("PluginB", VersionRange.Parse("[1.0.0, 2.0.0)"))
            ],
            ["Conflicting"] =
            [
                ("PluginA", VersionRange.Parse("[1.0.0, 2.0.0)")),
                ("PluginB", VersionRange.Parse("[3.0.0, 4.0.0)"))
            ]
        };

        // Act
        var conflicts = HostPackageVersionResolver.FindConflicts(requirements);

        // Assert
        Assert.Equal("Conflicting", Assert.Single(conflicts).PackageName);
    }
}
