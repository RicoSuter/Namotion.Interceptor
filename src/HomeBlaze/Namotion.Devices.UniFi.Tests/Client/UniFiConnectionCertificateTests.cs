using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Networking;
using Namotion.Devices.Networking.Tests.Testing;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Client;

public class UniFiConnectionCertificateTests
{
    [Fact]
    public async Task WhenNoPinIsGiven_ThenTheFirstKeyIsTrustedAndReported()
    {
        // Arrange
        await using var console = await FakeUniFiConsole.StartAsync();
        using var connection = UniFiConnection.Create(new UniFiConnectionOptions(console.HostAddress, FakeUniFiConsole.ApiKey, null), NullLogger.Instance);

        // Act
        var version = await connection.GetApplicationVersionAsync(CancellationToken.None);

        // Assert
        Assert.False(string.IsNullOrEmpty(version));
        Assert.Equal(console.PublicKeyPin, connection.TrustedPublicKeyPin);
        Assert.Equal(console.PublicKeyPin, connection.PresentedCertificate?.Pin);
    }

    [Fact]
    public async Task WhenThePresentedKeyDiffersFromThePin_ThenUniFiCertificateExceptionCarriesKeyAndFingerprint()
    {
        // Arrange
        await using var console = await FakeUniFiConsole.StartAsync();
        using var other = TestCertificates.Create();
        var otherPin = CertificateInfo.Create(other).Pin;
        using var connection = UniFiConnection.Create(new UniFiConnectionOptions(console.HostAddress, FakeUniFiConsole.ApiKey, otherPin), NullLogger.Instance);

        // Act
        var exception = await Assert.ThrowsAsync<UniFiCertificateException>(() => connection.GetApplicationVersionAsync(CancellationToken.None));

        // Assert
        Assert.Equal(console.PublicKeyPin, exception.PresentedPublicKeyPin);
        Assert.Equal(CertificateInfo.Create(console.Certificate).Fingerprint, exception.Fingerprint);
        Assert.Equal(0, console.RequestCount);
    }

    [Fact]
    public async Task WhenTheApiKeyIsWrong_ThenUniFiAuthenticationExceptionIsThrown()
    {
        // Arrange
        await using var console = await FakeUniFiConsole.StartAsync();
        using var connection = UniFiConnection.Create(new UniFiConnectionOptions(console.HostAddress, "wrong", null), NullLogger.Instance);

        // Act & Assert
        await Assert.ThrowsAsync<UniFiAuthenticationException>(() => connection.GetApplicationVersionAsync(CancellationToken.None));
    }

    [Fact]
    public void WhenOptionsAreFormatted_ThenTheApiKeyIsNotIncluded()
    {
        // Arrange
        var options = new UniFiConnectionOptions("192.168.1.1", "super-secret-api-key", "pin");

        // Act
        var text = options.ToString();

        // Assert
        Assert.DoesNotContain("super-secret-api-key", text, StringComparison.Ordinal);
        Assert.Contains("192.168.1.1", text, StringComparison.Ordinal);
    }
}
