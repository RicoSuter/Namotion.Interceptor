using System.Text.Json;

namespace HomeBlaze.E2E.Tests;

public class ThirdPartyNoticesTests
{
    [Fact]
    public void WhenAPackageShipsWithTheApplication_ThenTheThirdPartyNoticesNameIt()
    {
        // Arrange
        using var dependencies = JsonDocument.Parse(File.ReadAllBytes(GetPath("HomeBlaze.deps.json")));
        var shippedPackages = dependencies.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(library => library.Value.GetProperty("type").GetString() == "package")
            .Select(library => library.Name.Split('/')[0])
            .Where(name => !name.StartsWith("runtime.", StringComparison.Ordinal)); // Native parts of the package that needs them

        // Act
        var namedPackages = File.ReadLines(GetPath("Licenses", "THIRD-PARTY-NOTICES.txt"))
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
            .Select(line => line[2..]);

        // Assert, after an update of the packages change src/HomeBlaze/HomeBlaze/Licenses/THIRD-PARTY-NOTICES.txt.
        // More can be named, because a newer SDK leaves out a package whose version its framework already contains.
        Assert.Empty(shippedPackages.Except(namedPackages));
    }

    [Theory]
    [InlineData("Microsoft.AspNetCore.App.Internal.Assets")] // Has no library, so HomeBlaze.deps.json does not name it
    [InlineData("ManagedCodecs.Mjpeg")]
    public void WhenAPackageBringsANoticeFile_ThenItShipsWithTheApplication(string package)
    {
        // Act
        var files = Directory.GetFiles(GetPath("Licenses", "Packages", package));

        // Assert
        Assert.NotEmpty(files);
    }

    private static string GetPath(params ReadOnlySpan<string> path) => Path.Combine([AppContext.BaseDirectory, .. path]);
}
