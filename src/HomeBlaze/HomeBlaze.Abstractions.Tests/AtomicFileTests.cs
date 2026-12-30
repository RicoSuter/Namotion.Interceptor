using System.Text;

namespace HomeBlaze.Abstractions.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "AtomicFileTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void WhenBytesAreWrittenToAMissingDirectory_ThenTheFileHoldsThemAndNoTemporaryFileRemains()
    {
        // Arrange
        var path = Path.Combine(_directory, "Nested", "file.json");

        // Act
        AtomicFile.WriteAllBytes(path, "{}"u8);

        // Assert
        Assert.Equal("{}"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task WhenTextReplacesAFile_ThenTheFileHoldsItAsUtf8WithoutAByteOrderMark()
    {
        // Arrange
        var path = Path.Combine(_directory, "file.txt");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "old content");

        // Act
        await AtomicFile.WriteAllTextAsync(path, "Grüße", CancellationToken.None);

        // Assert
        Assert.Equal(Encoding.UTF8.GetBytes("Grüße"), await File.ReadAllBytesAsync(path));
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task WhenTheMoveFails_ThenTheTemporaryFileIsDeleted()
    {
        // Arrange
        var path = Path.Combine(_directory, "taken");
        Directory.CreateDirectory(path);

        // Act
        var syncException = Record.Exception(() => AtomicFile.WriteAllBytes(path, [1]));
        var asyncException = await Record.ExceptionAsync(() => AtomicFile.WriteAllBytesAsync(path, new byte[] { 1 }, CancellationToken.None));

        // Assert
        Assert.NotNull(syncException);
        Assert.NotNull(asyncException);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task WhenAWriteIsCanceled_ThenItThrowsAndLeavesTheFileAndNoTemporaryFile()
    {
        // Arrange
        var path = Path.Combine(_directory, "file.json");
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "old content");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var exception = await Record.ExceptionAsync(() => AtomicFile.WriteAllTextAsync(path, "new content", cancellation.Token));

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal("old content", await File.ReadAllTextAsync(path));
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData("file.json.0123456789abcdef0123456789abcdef.tmp", true)]
    [InlineData("file.json.0123456789ABCDEF0123456789ABCDEF.tmp", false)]
    [InlineData("file.json.notes.tmp", false)]
    [InlineData("file.json.x.json.0123456789abcdef0123456789abcdef.tmp", false)]
    [InlineData("file.jsonx0123456789abcdef0123456789abcdef.tmp", false)]
    [InlineData("file.json.0123456789abcdef0123456789abcdef.txt", false)]
    public void WhenAFileNameIsChecked_ThenOnlyTheNameOfATemporaryFileOfTheTargetIsOne(string fileName, bool isTemporaryFile)
    {
        // Act
        var result = AtomicFile.IsTemporaryFile(fileName, "file.json");

        // Assert
        Assert.Equal(isTemporaryFile, result);
    }

    [Fact]
    public async Task WhenTemporaryFilesAreDeleted_ThenTheFileAndTheTemporaryFilesOfOthersStay()
    {
        // Arrange
        const string suffix = ".0123456789abcdef0123456789abcdef.tmp";
        var path = Path.Combine(_directory, "file.json");
        var otherTemporaryFile = Path.Combine(_directory, "file.json.other" + suffix);
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(path, "content");
        await File.WriteAllTextAsync(path + suffix, "part");
        await File.WriteAllTextAsync(otherTemporaryFile, "part");

        // Act
        AtomicFile.DeleteTemporaryFiles(path);

        // Assert
        Assert.Equal([path, otherTemporaryFile], Directory.GetFiles(_directory).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void WhenTheDirectoryIsMissing_ThenNoTemporaryFileIsDeleted()
    {
        // Arrange
        var path = Path.Combine(_directory, "Missing", "file.json");

        // Act
        AtomicFile.DeleteTemporaryFiles(path);

        // Assert
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void WhenAPathHasNoDirectory_ThenTheFileIsWrittenToTheWorkingDirectory()
    {
        // Arrange
        var path = $"AtomicFileTests-{Guid.NewGuid():N}.json";
        var fullPath = Path.GetFullPath(path);
        try
        {
            // Act
            AtomicFile.WriteAllBytes(path, "{}"u8);

            // Assert
            Assert.True(File.Exists(fullPath));
        }
        finally
        {
            File.Delete(fullPath);
        }
    }
}
