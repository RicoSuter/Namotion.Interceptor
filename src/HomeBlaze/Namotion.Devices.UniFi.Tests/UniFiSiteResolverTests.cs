using Namotion.Devices.UniFi.Client.Generated.Models;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public class UniFiSiteResolverTests
{
    private static readonly Guid FirstSiteId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid SecondSiteId = Guid.Parse("00000000-0000-0000-0000-000000000002");

    [Fact]
    public void WhenTheConfiguredSiteIsTheInternalReferenceOfOneSiteAndTheNameOfAnother_ThenTheInternalReferenceWins()
    {
        // Arrange
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId, InternalReference = "default", Name = "office" },
            new() { Id = SecondSiteId, InternalReference = "office", Name = "Branch" }
        ];

        // Act
        var isResolved = UniFiSiteResolver.TryResolve(sites, "office", out var site, out var error);

        // Assert
        Assert.True(isResolved);
        Assert.Equal(SecondSiteId, site.Id);
        Assert.Equal("office", site.InternalReference);
        Assert.Empty(error);
    }

    [Fact]
    public void WhenTwoSitesShareANameAndTheInternalReferenceIsConfigured_ThenThatSiteIsResolved()
    {
        // Arrange
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId, InternalReference = "default", Name = "Home" },
            new() { Id = SecondSiteId, InternalReference = "second", Name = "Home" }
        ];

        // Act
        var isResolved = UniFiSiteResolver.TryResolve(sites, "second", out var site, out _);

        // Assert
        Assert.True(isResolved);
        Assert.Equal(SecondSiteId, site.Id);
    }

    [Fact]
    public void WhenSitesAreOffered_ThenTheInternalReferenceIsTheValueAndSitesThatCannotBeConfiguredAreLeftOut()
    {
        // Arrange
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId, InternalReference = "default", Name = "Home" },
            new() { Id = SecondSiteId, InternalReference = "second" },
            new() { Id = Guid.NewGuid(), Name = "Unreferenced" },
            new() { Id = Guid.NewGuid() },
            new() { InternalReference = "noid", Name = "No id" }
        ];

        // Act
        var options = sites.Select(UniFiSiteResolver.CreateOption).OfType<UniFiSiteOption>().ToArray();

        // Assert
        Assert.Equal(
            [new UniFiSiteOption("Home", "default"), new UniFiSiteOption("second", "second"), new UniFiSiteOption("Unreferenced", "Unreferenced")],
            options);
    }
}
