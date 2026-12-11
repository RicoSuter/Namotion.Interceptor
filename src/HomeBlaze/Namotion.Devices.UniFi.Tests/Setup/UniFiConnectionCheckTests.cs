using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Setup;
using Namotion.Devices.UniFi.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Setup;

public class UniFiConnectionCheckTests
{
    [Fact]
    public async Task WhenTheCheckSucceeds_ThenTheResultHasVersionSitesAndPin()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        var expected = CertificateInfo.Create(fake.Certificate);

        // Act
        var result = await UniFiConnectionCheck.CheckAsync(fake.HostAddress, FakeUniFiConsole.ApiKey, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(fake.HostAddress, result.HostAddress);
        Assert.Null(result.ErrorMessage);
        Assert.False(string.IsNullOrEmpty(result.ApplicationVersion));
        Assert.Equal([new UniFiSiteOption("Site 01", "default")], result.Sites);
        Assert.Equal(expected.Pin, result.PublicKeyPin);
        Assert.Equal(expected.Fingerprint, result.CertificateFingerprint);
    }

    [Fact]
    public async Task WhenTheApiKeyIsRejected_ThenTheCheckSaysSo()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();

        // Act
        var result = await UniFiConnectionCheck.CheckAsync(fake.HostAddress, "wrong-key", CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal("API key rejected. Check the key and that its admin still exists.", result.ErrorMessage);
        Assert.Empty(result.Sites);
    }

    [Fact]
    public async Task WhenTheConsoleIsNotReachable_ThenTheCheckSaysSo()
    {
        // Arrange
        var hostAddress = $"127.0.0.1:{LoopbackPorts.GetFreePort()}";

        // Act
        var result = await UniFiConnectionCheck.CheckAsync(hostAddress, "key", CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(hostAddress, result.HostAddress);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public async Task WhenNoApiKeyIsGiven_ThenTheCheckSaysSoWithoutContactingTheConsole()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();

        // Act
        var result = await UniFiConnectionCheck.CheckAsync(fake.HostAddress, "", CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal("No API key configured.", result.ErrorMessage);
        Assert.Equal(0, fake.RequestCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://unifi.local")]
    [InlineData("unifi local")]
    [InlineData("[unifi.local]")]
    [InlineData("fe80::1%eth0")]
    public async Task WhenTheHostAddressIsInvalid_ThenTheCheckSaysSo(string hostAddress)
    {
        // Act
        var result = await UniFiConnectionCheck.CheckAsync(hostAddress, "key", CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Null(result.HostAddress);
        Assert.Equal(UniFiConnectionCheck.InvalidHostAddressMessage, result.ErrorMessage);
    }

    [Fact]
    public async Task WhenTheTokenIsAlreadyCanceled_ThenCheckAsyncThrows()
    {
        // Arrange
        await using var fake = await FakeUniFiConsole.StartAsync();
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UniFiConnectionCheck.CheckAsync(fake.HostAddress, FakeUniFiConsole.ApiKey, cancellationTokenSource.Token));
    }

    [Theory]
    [InlineData("192.168.1.1", "192.168.1.1")]
    [InlineData("  192.168.1.1  ", "192.168.1.1")]
    [InlineData("192.168.1.1:8443", "192.168.1.1:8443")]
    [InlineData("unifi.local", "unifi.local")]
    [InlineData("unifi", "unifi")]
    [InlineData("unifi:443", "unifi:443")]
    [InlineData("bücher.example", "bücher.example")]
    [InlineData("fd00::1", "fd00::1")]
    [InlineData("[fd00::1]", "fd00::1")]
    [InlineData("[fd00::1]:8443", "[fd00::1]:8443")]
    public void WhenTheHostAddressIsValid_ThenItIsNormalized(string input, string expected)
    {
        // Act
        var isValid = UniFiConnectionCheck.TryNormalizeHostAddress(input, out var normalized);

        // Assert
        Assert.True(isValid);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("http://unifi.local")]
    [InlineData("https://192.168.1.1")]
    [InlineData("192.168.1.1:")]
    [InlineData("192.168.1.1:0")]
    [InlineData("192.168.1.1:65536")]
    [InlineData("192.168.1.1:x")]
    [InlineData("[fd00::1]x")]
    [InlineData("[fd00::1]:")]
    [InlineData("unifi.local/path")]
    [InlineData("unifi local")]
    [InlineData("unifi\tlocal")]
    [InlineData("[unifi.local]")]
    [InlineData("[unifi.local]:443")]
    [InlineData("[fd00::1")]
    [InlineData("fe80::1%eth0")]
    [InlineData("[fe80::1%eth0]:443")]
    [InlineData("fe80::1%@evil.example")]
    [InlineData("[fe80::1%@evil.example]")]
    [InlineData("fe80::1%@evil.example?")]
    [InlineData("fe80::1%@evil.example#")]
    [InlineData("fe80::1%x\\evil")]
    [InlineData("user@unifi.local")]
    public void WhenTheHostAddressIsInvalid_ThenItIsRejected(string? input)
    {
        // Act
        var isValid = UniFiConnectionCheck.TryNormalizeHostAddress(input, out var normalized);

        // Assert
        Assert.False(isValid);
        Assert.Equal(string.Empty, normalized);
    }
}
