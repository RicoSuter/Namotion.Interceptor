namespace Namotion.Devices.Matter.Tests.ThreadNetwork;

public class ThreadBorderRouterUrlTests
{
    [Theory]
    [InlineData("http://127.0.0.1:8081", true)]
    [InlineData("https://router.local/", true)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("/data/Matter/Thread/otbr.sock", false)]
    [InlineData("unix://data/otbr.sock", false)]
    [InlineData("unix:///data/Matter/Thread/", false)]
    [InlineData("ws://127.0.0.1:8081", false)]
    [InlineData("http://127.0.0.1:8081/node", false)]
    [InlineData("http://127.0.0.1:8081/?a=b", false)]
    [InlineData("http://name@127.0.0.1:8081", false)]
    public void WhenUrlIsChecked_ThenOnlyAnAddressOrNoneIsValid(string? url, bool isValid)
    {
        // Act & Assert
        Assert.Equal(isValid, MatterController.GetThreadBorderRouterUrlError(url) is null);
    }

    [Fact]
    public void WhenASocketUrlIsChecked_ThenItIsValidExceptOnWindows()
    {
        // Act
        var error = MatterController.GetThreadBorderRouterUrlError("unix:///data/Matter/Thread/otbr.sock");

        // Assert
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal("unix:// URLs are not supported on Windows, where the border router does not run; use http://host:port.", error);
        }
        else
        {
            Assert.Null(error);
        }
    }
}
