using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Authentication;

public class ShellyNoncePoolTests
{
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly ShellyNoncePool _pool;

    public ShellyNoncePoolTests()
    {
        _pool = new ShellyNoncePool(_timeProvider);
    }

    private ShellyNonce CreateNonce() =>
        _pool.Create(new ShellyChallenge("realm", "nonce", IsStale: false, LegacyCount: null));

    private List<ShellyNonce> RentAll()
    {
        var nonces = new List<ShellyNonce>();
        while (_pool.Rent() is { } nonce)
        {
            nonces.Add(nonce);
        }

        return nonces;
    }

    [Fact]
    public void WhenManyNoncesAreReturnedConcurrently_ThenOnlyTwoAreKept()
    {
        for (var round = 0; round < 500; round++)
        {
            // Arrange
            var nonces = Enumerable.Range(0, 16).Select(_ => CreateNonce()).ToArray();

            // Act
            Parallel.ForEach(nonces, _pool.Return);

            // Assert
            Assert.Equal(ShellyNoncePool.MaximumIdle, RentAll().Count);
        }
    }

    [Fact]
    public void WhenMoreNoncesAreReturnedThanKept_ThenTheMostUsedOnesAreKeptAndRentedFirst()
    {
        // Arrange: the device can replace a nonce that was used once, but holds one that was used more for an hour.
        var nonces = new[] { 1, 7, 3, 9 }.Select(useCount =>
        {
            var nonce = CreateNonce();
            nonce.UseCount = useCount;
            return nonce;
        }).ToArray();

        // Act
        Array.ForEach(nonces, _pool.Return);

        // Assert
        Assert.Equal([9, 7], RentAll().Select(nonce => nonce.UseCount));
    }

    [Theory]
    [InlineData(24_999, 49, true)]
    [InlineData(25_000, 49, false)]
    [InlineData(1, 50, false)]
    public void WhenANonceIsNearItsLimits_ThenItIsNotRented(int useCount, int ageInMinutes, bool expectedIsRented)
    {
        // Arrange
        var nonce = CreateNonce();
        nonce.UseCount = useCount;
        _pool.Return(nonce);

        // Act
        _timeProvider.Advance(TimeSpan.FromMinutes(ageInMinutes));

        // Assert
        Assert.Equal(expectedIsRented, _pool.Rent() is not null);
    }
}
