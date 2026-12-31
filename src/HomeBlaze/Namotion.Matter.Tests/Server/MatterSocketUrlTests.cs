using Namotion.Matter.Server;

namespace Namotion.Matter.Tests.Server;

public class MatterSocketUrlTests
{
    [Theory]
    [InlineData("unix:///data/Matter/Server/matter.sock", "/data/Matter/Server/matter.sock")]
    [InlineData("unix:///tmp/a%20b%23c%25d.sock", "/tmp/a b#c%d.sock")]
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
    [InlineData("unix:///C:/Users/runner/matter.sock")]
    [InlineData(@"unix://C:\Users\runner\matter.sock")]
    [InlineData("unix:///data/matter.sock?timeout=5")]
    [InlineData("unix:///data/matter.sock#socket")]
    [InlineData("unix:///data/matter%00.sock")]
    [InlineData("unix:///data/matter%0A.sock")]
    [InlineData("ws://localhost:5580/ws")]
    public void WhenUrlDoesNotNameASocketByAnAbsoluteUnixPath_ThenNoPathIsRead(string url)
    {
        // Act
        var isSocket = MatterSocketUrl.TryGetPath(new Uri(url), out var path);

        // Assert
        Assert.False(isSocket);
        Assert.Null(path);
    }
}
