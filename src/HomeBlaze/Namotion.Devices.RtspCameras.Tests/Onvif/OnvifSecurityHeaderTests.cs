using System.Xml.Linq;
using Namotion.Devices.RtspCameras.Onvif;

namespace Namotion.Devices.RtspCameras.Tests.Onvif;

public class OnvifSecurityHeaderTests
{
    private static readonly DateTimeOffset Time = new(2010, 9, 16, 7, 50, 45, TimeSpan.Zero);

    [Fact]
    public void WhenDigestIsComputed_ThenItIsTheOneOfTheExampleOfOnvif()
    {
        // Arrange: from the ONVIF Application Programmer's Guide
        var nonce = Convert.FromBase64String("LKqI6G/AikKCQrN0zqZFlg==");

        // Act
        var digest = OnvifSecurityHeader.ComputeDigest(nonce, "2010-09-16T07:50:45Z", "userpassword");

        // Assert
        Assert.Equal("tuOSpGlFlIXsozq4HFNeeGeFLEI=", digest);
    }

    [Fact]
    public void WhenHeadersAreCreated_ThenEachHasItsOwnNonceAndNeverThePassword()
    {
        // Act
        var headers = new[] { OnvifSecurityHeader.Create("viewer", "secret", Time), OnvifSecurityHeader.Create("viewer", "secret", Time) };

        // Assert
        Assert.All(headers, header => Assert.DoesNotContain("secret", header.ToString(), StringComparison.Ordinal));
        var nonces = headers.Select(header => header.Descendants().Single(element => element.Name.LocalName == "Nonce").Value).ToArray();
        Assert.All(nonces, nonce => Assert.Equal(16, Convert.FromBase64String(nonce).Length));
        Assert.NotEqual(nonces[0], nonces[1]);
        Assert.All(headers, header => Assert.Equal("2010-09-16T07:50:45Z", header.Descendants().Single(element => element.Name.LocalName == "Created").Value));
    }

    [Fact]
    public void WhenLoginHasSpecialCharacters_ThenTheHeaderIsStillValidXml()
    {
        // Act
        var header = OnvifSecurityHeader.Create("<a&\"b>", null, Time);

        // Assert
        Assert.Equal("<a&\"b>", XElement.Parse(header.ToString()).Descendants().Single(element => element.Name.LocalName == "Username").Value);
    }
}
