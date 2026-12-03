namespace Namotion.Devices.Matter.Tests;

public class ThreadBorderRouterUrlTests
{
    [Theory]
    [InlineData("unix:///data/Matter/Thread/otbr.sock", true)]
    [InlineData("http://127.0.0.1:8081", true)]
    [InlineData("https://router.local/", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("/data/Matter/Thread/otbr.sock", false)]
    [InlineData("unix://data/otbr.sock", false)]
    [InlineData("unix:///data/Matter/Thread/", false)]
    [InlineData("ws://127.0.0.1:8081", false)]
    [InlineData("http://127.0.0.1:8081/node", false)]
    [InlineData("http://127.0.0.1:8081/?a=b", false)]
    [InlineData("http://name@127.0.0.1:8081", false)]
    public void WhenUrlIsChecked_ThenOnlyAnAddressIsValid(string? url, bool isValid)
    {
        // Act & Assert
        Assert.Equal(isValid, ThreadBorderRouterUrl.IsValid(url));
    }
}
