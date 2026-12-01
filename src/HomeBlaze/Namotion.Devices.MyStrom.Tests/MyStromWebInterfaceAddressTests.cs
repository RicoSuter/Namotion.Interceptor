using Xunit;

namespace Namotion.Devices.MyStrom.Tests;

public class MyStromWebInterfaceAddressTests
{
    [Theory]
    [InlineData("192.0.2.59", "http://192.0.2.59/")]
    [InlineData(" 192.0.2.59 ", "http://192.0.2.59/")]
    [InlineData("192.0.2.59:8080", "http://192.0.2.59:8080/")]
    [InlineData("switch", "http://switch/")]
    [InlineData("switch.test", "http://switch.test/")]
    [InlineData("my_switch.test:8080", "http://my_switch.test:8080/")]
    [InlineData("[2001:db8::59]", "http://[2001:db8::59]/")]
    [InlineData("[2001:db8::59]:8080", "http://[2001:db8::59]:8080/")]
    public void WhenTheHostAddressIsAHostWithAnOptionalPort_ThenTheWebInterfaceIsItsHttpAddress(string hostAddress, string expected)
    {
        // Act
        var address = MyStromSwitch.GetWebInterfaceAddress(hostAddress);

        // Assert
        Assert.Equal(expected, address?.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("javascript://switch.test/%0aalert(1)")]
    [InlineData("data:text/html,test")]
    [InlineData("file:///etc/hosts")]
    [InlineData("http://192.0.2.59")]
    [InlineData("https://192.0.2.59")]
    [InlineData("//192.0.2.59")]
    [InlineData("user@192.0.2.59")]
    [InlineData("user:password@192.0.2.59")]
    [InlineData("192.0.2.59@other.test")]
    [InlineData("[::1%@other.test/64]")]
    [InlineData("192.0.2.59/relay?state=0")]
    [InlineData("192.0.2.59?state=0")]
    [InlineData("192.0.2.59#fragment")]
    [InlineData("192.0.2.59\\relay")]
    [InlineData("192.0.2.59:port")]
    [InlineData("192.0.2.59:99999")]
    [InlineData("192.0. 2.59")]
    [InlineData("switch\n.test")]
    [InlineData("switch\t.test")]
    [InlineData("switch\0.test")]
    [InlineData("switch\u2003.test")]
    [InlineData("2001:db8::59")]
    [InlineData("[2001:db8::59]toggle")]
    [InlineData("[::1].other.test")]
    public void WhenTheHostAddressIsAnythingElse_ThenThereIsNoWebInterface(string? hostAddress)
    {
        // Act & Assert
        Assert.Null(MyStromSwitch.GetWebInterfaceAddress(hostAddress));
    }
}
