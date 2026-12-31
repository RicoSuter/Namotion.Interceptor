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
        using var handle = registry.Add("P", "1.0.0", packageDirectory);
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
        var handle = registry.Add("P", "1.0.0", CreatePackage("P", true, "a.css"));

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
        var staleHandle = registry.Add("P", "1.0.0", packageDirectory);
        staleHandle.Dispose();
        using var handle = registry.Add("P", "1.0.0", packageDirectory);

        // Act
        staleHandle.Dispose();

        // Assert
        Assert.True(registry.TryGetDirectory("P", out _));
        Assert.Equal(["_content/P/P.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Theory]
    [InlineData("P")]
    [InlineData("p")]
    public void WhenAnotherVersionOfAPackageIsAdded_ThenItThrows(string secondName)
    {
        // Arrange
        var registry = CreateRegistry();
        using var handle = registry.Add("P", "1.0.0", CreatePackage("P", true, "a.css"));
        var otherDirectory = CreatePackage("Other", true, "a.css");

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => registry.Add(secondName, "2.0.0", otherDirectory));
        Assert.Contains("1.0.0", exception.Message);
        Assert.Contains("2.0.0", exception.Message);
    }

    [Fact]
    public void WhenTheSameVersionIsAddedTwice_ThenTheFolderOfALiveRegistrationIsServedUntilTheLastHandleIsDisposed()
    {
        // Arrange
        var registry = CreateRegistry();
        var firstDirectory = CreatePackage("First", true, "P.bundle.scp.css");
        var secondDirectory = CreatePackage("Second", true, "P.bundle.scp.css");
        var raisedCount = 0;
        registry.Changed += () => raisedCount++;
        var firstHandle = registry.Add("P", "1.0.0", firstDirectory);
        var secondHandle = registry.Add("p", "1.0.0", secondDirectory);

        // Act
        firstHandle.Dispose();
        firstHandle.Dispose();
        registry.TryGetDirectory("P", out var directoryAfterFirstDispose);
        var styleSheetsAfterFirstDispose = registry.StyleSheets.ToArray();
        secondHandle.Dispose();

        // Assert
        Assert.Equal(Path.Combine(secondDirectory, "staticwebassets") + Path.DirectorySeparatorChar, directoryAfterFirstDispose);
        Assert.Equal(["_content/P/P.bundle.scp.css"], styleSheetsAfterFirstDispose);
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
        Assert.Equal(2, raisedCount);
    }

    [Fact]
    public void WhenAPackageHasAStyleBundle_ThenItsStyleSheetIsListed()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.abc123.bundle.scp.css", "other.css");

        // Act
        using var handle = registry.Add("P", "1.0.0", packageDirectory);

        // Assert
        Assert.Equal(["_content/P/P.abc123.bundle.scp.css"], registry.StyleSheets.ToArray());
    }

    [Fact]
    public void WhenAPackageHasNoStaticFiles_ThenNothingIsRegistered()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", false);
        var raisedCount = 0;
        registry.Changed += () => raisedCount++;

        // Act
        using var handle = registry.Add("P", "1.0.0", packageDirectory);

        // Assert
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
        Assert.Equal(0, raisedCount);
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
        var handle = registry.Add("P", "1.0.0", packageDirectory);
        handle.Dispose();
        handle.Dispose();

        // Assert
        Assert.Equal(2, observedStyleSheets.Count);
        Assert.Equal(["_content/P/P.bundle.scp.css"], observedStyleSheets[0]);
        Assert.Empty(observedStyleSheets[1]);
    }

    [Fact]
    public void WhenAChangedHandlerThrows_ThenTheRegistrationAndItsRemovalStillCompleteAndTheHandlersAfterItAreRaised()
    {
        // Arrange
        var registry = CreateRegistry();
        var packageDirectory = CreatePackage("P", true, "P.bundle.scp.css");
        var raisedCount = 0;
        registry.Changed += () => throw new InvalidOperationException("handler failure");
        registry.Changed += () => raisedCount++;

        // Act
        var handle = registry.Add("P", "1.0.0", packageDirectory);
        var foundWhileRegistered = registry.TryGetDirectory("P", out _);
        handle.Dispose();

        // Assert
        Assert.True(foundWhileRegistered);
        Assert.False(registry.TryGetDirectory("P", out _));
        Assert.Empty(registry.StyleSheets);
        Assert.Equal(2, raisedCount);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            try { Directory.Delete(_root, true); } catch { }
        }
    }
}
