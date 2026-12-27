namespace HomeBlaze.History.Sqlite.Tests;

/// <summary>
/// Unit tests for the pure <see cref="SqliteDatabaseLocation.Resolve"/> path resolver.
/// </summary>
public sealed class SqliteDatabaseLocationTests
{
    private static readonly string DataDirectory = Path.Combine(Path.GetTempPath(), "homeblaze-instance");
    private static readonly string SubjectDirectory = Path.Combine(DataDirectory, "Subjects", "0123456789abcdef");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WhenThePathIsEmpty_ThenTheSubjectFolderIsUsed(string? configuredPath)
    {
        // Act
        var resolved = SqliteDatabaseLocation.Resolve(configuredPath, DataDirectory, SubjectDirectory);

        // Assert
        Assert.Equal(SubjectDirectory, resolved);
    }

    [Fact]
    public void WhenThePathIsEmptyAndThereIsNoSubjectFolder_ThenLocalApplicationDataIsUsed()
    {
        // Act
        var resolved = SqliteDatabaseLocation.Resolve(string.Empty, DataDirectory, null);

        // Assert
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeBlaze", "Sqlite"),
            resolved);
    }

    [Theory]
    [InlineData("MyHistory")]
    [InlineData("  MyHistory  ")]
    public void WhenThePathIsRelative_ThenItResolvesAgainstTheDataDirectory(string configuredPath)
    {
        // Act
        var resolved = SqliteDatabaseLocation.Resolve(configuredPath, DataDirectory, null);

        // Assert
        Assert.Equal(Path.Combine(DataDirectory, "MyHistory"), resolved);
    }

    [Fact]
    public void WhenThePathIsRelativeAndThereIsNoDataDirectory_ThenItResolvesAgainstTheWorkingDirectory()
    {
        // Act
        var resolved = SqliteDatabaseLocation.Resolve("MyHistory", null, null);

        // Assert
        Assert.Equal(Path.GetFullPath("MyHistory"), resolved);
    }

    [Fact]
    public void WhenThePathIsRooted_ThenItIsUsedAsIs()
    {
        // Arrange
        var configuredPath = Path.Combine(Path.GetTempPath(), "abs-hist");

        // Act
        var resolved = SqliteDatabaseLocation.Resolve(configuredPath, DataDirectory, null);

        // Assert
        Assert.Equal(configuredPath, resolved);
    }
}
