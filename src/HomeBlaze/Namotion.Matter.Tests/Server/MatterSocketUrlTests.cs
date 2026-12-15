using Namotion.Matter.Server;

namespace Namotion.Matter.Tests.Server;

public class MatterSocketUrlTests
{
    [Theory]
    [InlineData("/data/Matter/Server/matter.sock", "unix:///data/Matter/Server/matter.sock")]
    [InlineData(@"C:\Users\runneradmin\AppData\Local\Temp\matter.sock", "unix:///C:/Users/runneradmin/AppData/Local/Temp/matter.sock")]
    [InlineData("/tmp/a b#c%d.sock", "unix:///tmp/a%20b%23c%25d.sock")]
    public void WhenUrlIsCreatedFromAPath_ThenItIsTheUnixUrlWithThreeSlashesAndGivesThePathBack(string socketPath, string expectedUrl)
    {
        // Act
        var url = MatterSocketUrl.FromPath(socketPath);

        // Assert
        Assert.Equal(expectedUrl, url.AbsoluteUri);
        Assert.True(MatterSocketUrl.TryGetPath(url, out var path));
        Assert.Equal(socketPath, path);
    }

    [Theory]
    [InlineData("unix:///data/Matter/Server/matter.sock", "/data/Matter/Server/matter.sock")]
    [InlineData("unix:///C:/Users/runner/matter.sock", @"C:\Users\runner\matter.sock")]
    [InlineData(@"unix://C:\Users\runner\matter.sock", @"C:\Users\runner\matter.sock")]
    public void WhenUrlNamesASocketByAnAbsolutePath_ThenThePathIsRead(string url, string expectedPath)
    {
        // Act
        var isSocket = MatterSocketUrl.TryGetPath(new Uri(url), out var path);

        // Assert
        Assert.True(isSocket);
        Assert.Equal(expectedPath, path);
    }

    [Theory]
    [InlineData("unix://data/Matter/Server/matter.sock")]
    [InlineData("unix:relative.sock")]
    [InlineData("unix:///")]
    [InlineData("unix:///data/")]
    [InlineData("unix:///C:/")]
    [InlineData("ws://localhost:5580/ws")]
    public void WhenUrlDoesNotNameASocketByAnAbsolutePath_ThenNoPathIsRead(string url)
    {
        // Act
        var isSocket = MatterSocketUrl.TryGetPath(new Uri(url), out var path);

        // Assert
        Assert.False(isSocket);
        Assert.Null(path);
    }

    [Theory]
    [InlineData("relative.sock")]
    [InlineData(@"Temp\matter.sock")]
    public void WhenPathIsNotAbsolute_ThenCreatingTheUrlThrows(string socketPath)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => MatterSocketUrl.FromPath(socketPath));
    }
}
