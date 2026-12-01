using System.Text.Json;
using Namotion.Devices.Shelly.Authentication;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

// The expected responses are computed outside of .NET.
public class ShellyDigestTests
{
    private const string Realm = "shellypro4pm-f008d1d8b8b8";

    [Fact]
    public void WhenComputingTheExampleOfRfc7616_ThenResponseMatches()
    {
        // Act
        var response = ShellyDigest.ComputeResponse(
            "Mufasa", "http-auth@example.org", "Circle of Life", "7ypf/xlj9XXwfDPEoM4URrv/xwf94BcCAzFZH4GiTo0v",
            "00000001", "f2/wE4q74E6zIJEtWaHKaf5wv/H5QzzpXusqGemxURZJ", "GET", "/dir/index.html");

        // Assert
        Assert.Equal("753927fa0e85d155564e2e272a28d1802ca10daf4496794697cf8db5856cb6c1", response);
    }

    [Theory]
    [InlineData("60dc59c6", 1, "00000001", "aaf25b7994233840d5a5c3e7ba685d977b7fcd77008c2369cd716a6f3d18e003")]         // before 2.0.0
    [InlineData("AAAAAABnbm9uY2U=", 10, "0000000a", "3147573c6d962dac38f121f6d113f4a423a8aeb654f76b19c29a7aeaed7327b1")] // 2.0.0 and later
    public void WhenCreatingHttpHeader_ThenItHashesMethodAndUriWithQueryOnEveryFirmware(
        string nonce, int count, string expectedCount, string expectedResponse)
    {
        // Act
        var parameter = ShellyDigest.CreateHeaderParameter(
            "mypass", Realm, nonce, count, "0a4f113b", "GET", "/rpc/Switch.Set?id=0&on=true");

        // Assert
        Assert.Equal(
            $"username=\"admin\", realm=\"{Realm}\", nonce=\"{nonce}\", uri=\"/rpc/Switch.Set?id=0&on=true\", " +
            $"algorithm=SHA-256, qop=auth, nc={expectedCount}, cnonce=\"0a4f113b\", response=\"{expectedResponse}\"",
            parameter);
    }

    [Fact]
    public void WhenFrameAnswersLegacyChallenge_ThenNonceStaysNumericAndCountOfChallengeIsHashedButNotSent()
    {
        // Arrange
        var challenge = ShellyChallenge.ParseMessage(
            $$"""{"auth_type": "digest", "nonce": 1625053638, "nc": 1, "realm": "{{Realm}}", "algorithm": "SHA-256"}""");

        // Act
        var authentication = JsonSerializer.SerializeToElement(ShellyDigest.CreateFrame("mypass", challenge!, 313273957));

        // Assert
        Assert.Equal(1625053638, authentication.GetProperty("nonce").GetInt64());
        Assert.False(authentication.TryGetProperty("nc", out _));
        Assert.Equal(313273957, authentication.GetProperty("cnonce").GetInt64());
        Assert.Equal("1a604df503dd0db420761c04e80ab962e35d2fbb3be2a5910cd738b1807d50b8", authentication.GetProperty("response").GetString());
    }

    [Fact]
    public void WhenFrameAnswersCurrentChallenge_ThenCountIsSentWithEightDigits()
    {
        // Arrange
        var challenge = ShellyChallenge.ParseMessage(
            $$"""{"auth_type": "digest", "nonce": "AAAAAABnbm9uY2U=", "realm": "{{Realm}}", "algorithm": "SHA-256", "stale": true}""");

        // Act
        var authentication = JsonSerializer.SerializeToElement(ShellyDigest.CreateFrame("mypass", challenge!, 313273957));

        // Assert
        Assert.True(challenge!.IsStale);
        Assert.Equal("admin", authentication.GetProperty("username").GetString());
        Assert.Equal(Realm, authentication.GetProperty("realm").GetString());
        Assert.Equal("SHA-256", authentication.GetProperty("algorithm").GetString());
        Assert.Equal("AAAAAABnbm9uY2U=", authentication.GetProperty("nonce").GetString());
        Assert.Equal("00000001", authentication.GetProperty("nc").GetString());
        Assert.Equal("ba1a66b97046a4497ef15b55468c925f4928f227879e4833cc159464ecb80cb6", authentication.GetProperty("response").GetString());
    }

    [Theory]
    [InlineData("qop=\"auth\", realm=\"r\", nonce=\"a+/=\", algorithm=SHA-256", false)]
    [InlineData("algorithm=\"sha-256\",nonce=\"a+/=\",realm=\"r\",qop=\"auth,auth-int\",stale=TRUE", true)]
    public void WhenHeaderIsASha256Challenge_ThenItIsParsed(string parameter, bool expectedIsStale)
    {
        // Act
        var challenge = ShellyChallenge.ParseHeader("Digest", parameter);

        // Assert
        Assert.NotNull(challenge);
        Assert.Equal("r", challenge.Realm);
        Assert.Equal("a+/=", challenge.Nonce);
        Assert.Equal(expectedIsStale, challenge.IsStale);
    }

    [Theory]
    [InlineData("Basic", "realm=\"r\"")]
    [InlineData("Digest", null)]
    [InlineData("Digest", "qop=\"auth\", realm=\"r\", nonce=\"n\"")]                           // MD5 by default
    [InlineData("Digest", "qop=\"auth\", realm=\"r\", nonce=\"n\", algorithm=MD5")]
    [InlineData("Digest", "qop=\"auth-int\", realm=\"r\", nonce=\"n\", algorithm=SHA-256")]
    [InlineData("Digest", "qop=\"auth\", realm=\"r\", algorithm=SHA-256")]
    [InlineData("Digest", "qop=\"auth\", realm=\"r\\\"x\", nonce=\"n\", algorithm=SHA-256")]
    public void WhenHeaderIsNoSha256Challenge_ThenItIsNotAnswered(string scheme, string? parameter)
    {
        // Act & Assert
        Assert.Null(ShellyChallenge.ParseHeader(scheme, parameter));
    }

    [Theory]
    [InlineData("Unauthorized")]
    [InlineData("[]")]
    [InlineData("""{"auth_type": "digest", "nonce": 1, "realm": "r", "algorithm": "MD5"}""")]
    [InlineData("""{"auth_type": "basic", "nonce": 1, "realm": "r", "algorithm": "SHA-256"}""")]
    [InlineData("""{"auth_type": "digest", "nonce": null, "realm": "r", "algorithm": "SHA-256"}""")]
    [InlineData("""{"auth_type": "digest", "nonce": 1, "algorithm": "SHA-256"}""")]
    public void WhenMessageIsNoSha256Challenge_ThenItIsNotAnswered(string message)
    {
        // Act & Assert
        Assert.Null(ShellyChallenge.ParseMessage(message));
    }
}
