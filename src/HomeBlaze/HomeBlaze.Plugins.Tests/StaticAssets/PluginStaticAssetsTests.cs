using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests.StaticAssets;

public class PluginStaticAssetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PluginStaticAssetsTests_" + Guid.NewGuid().ToString("N"));

    private PluginStaticAssets CreateRegistry() => new(NullLogger<PluginStaticAssets>.Instance);

    private string CreatePackage(string name, bool withStaticWebAssets, params string[] files)
    {
        var packageDirectory = Path.Combine(_root, name);
        Directory.CreateDirectory(packageDirectory);
        if (withStaticWebAssets)
        {
            var assetsDirectory = Path.Combine(packageDirectory, "staticwebassets");
            Directory.CreateDirectory(assetsDirectory);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(assetsDirectory, file), "content");
            }
        }

        return packageDirectory;
    }

    [Fact]
    public void WhenAPackageIsAdded_ThenItsDirectoryIsFound()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "a.css");

        // Act
        using var handle = registry.Add("P", packageDirectory);
        var found = registry.TryGetDirectory("P", out var directory);

        // Assert
        Assert.True(found);
        Assert.Equal(Path.Combine(packageDirectory, "staticwebassets") + Path.DirectorySeparatorChar, directory);
    }

    [Fact]
    public void WhenTheHandleIsDisposed_ThenThePackageIsGone()
    {
        // Arrange
        var registry = CreateRegistry();
        var handle = registry.Add("P", CreatePackage("P", true, "a.css"));

        // Act
        handle.Dispose();

        // Assert
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
    }

    [Fact]
    public void WhenADisposedHandleIsDisposedAgain_ThenTheReAddedPackageStays()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.bundle.scp.css");
        var staleHandle = registry.Add("P", packageDirectory);
        staleHandle.Dispose();
        using var handle = registry.Add("P", packageDirectory);

        // Act
        staleHandle.Dispose();

        // Assert
        Assert.True(registry.TryGetDirectory("P", out _));
        Assert.Equal(["_content/P/P.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Theory]
    [InlineData("P")]
    [InlineData("p")]
    public void WhenTheSameNameIsAddedTwice_ThenItThrows(string secondName)
    {
        // Arrange
        var registry = CreateRegistry();
        using var handle = registry.Add("P", CreatePackage("P", true, "a.css"));
        var otherDirectory = CreatePackage("Other", true, "a.css");

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => registry.Add(secondName, otherDirectory));
    }

    [Fact]
    public void WhenAPackageHasAStyleBundle_ThenItsStyleSheetIsListed()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.abc123.bundle.scp.css", "other.css");

        // Act
        using var handle = registry.Add("P", packageDirectory);

        // Assert
        Assert.Equal(["_content/P/P.abc123.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Fact]
    public void WhenAPackageHasNoStaticFiles_ThenNothingIsRegistered()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", false);

        // Act
        using var handle = registry.Add("P", packageDirectory);

        // Assert
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
    }

    [Fact]
    public void WhenAPackageIsAddedAndRemoved_ThenChangedIsRaisedAfterEachWithTheNewStyleSheets()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.bundle.scp.css");
        var observedStyleSheets = new List<string[]>();
        registry.Changed += () => observedStyleSheets.Add(registry.StyleSheets.ToArray());

        // Act
        var handle = registry.Add("P", packageDirectory);
        handle.Dispose();
        handle.Dispose();

        // Assert
        Assert.Equal(2, observedStyleSheets.Count);
        Assert.Equal(["_content/P/P.bundle.scp.css"], observedStyleSheets[0]);
        Assert.Empty(observedStyleSheets[1]);
    }

    [Fact]
    public void WhenAChangedHandlerThrows_ThenTheRegistrationAndItsRemovalStillComplete()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.bundle.scp.css");
        registry.Changed += () => throw new InvalidOperationException("handler failure");

        // Act
        var handle = registry.Add("P", packageDirectory);
        var foundWhileRegistered = registry.TryGetDirectory("P", out _);
        handle.Dispose();

        // Assert
        Assert.True(foundWhileRegistered);
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
    }

    [Fact]
    public void WhenAPackageWithoutStaticFilesIsAdded_ThenChangedIsNotRaised()
    {
        // Arrange
        var registry = CreateRegistry();
        var raisedCount = 0;
        registry.Changed += () => raisedCount++;

        // Act
        using var handle = registry.Add("P", CreatePackage("P", false));

        // Assert
        Assert.Equal(0, raisedCount);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try { Directory.Delete(_root, true); } catch { }
        }
    }
}
