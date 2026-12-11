using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Setup;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Setup;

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
    public void WhenSitesAreOffered_ThenTheInternalReferenceIsTheValueAndSitesWithoutAnIdAreLeftOut()
    {
        // Arrange
        var unreferencedSiteId = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var anonymousSiteId = Guid.Parse("00000000-0000-0000-0000-000000000004");
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId, InternalReference = "default", Name = "Home" },
            new() { Id = SecondSiteId, InternalReference = "second" },
            new() { Id = unreferencedSiteId, Name = "Unreferenced" },
            new() { Id = anonymousSiteId },
            new() { InternalReference = "noid", Name = "No id" }
        ];

        // Act
        var options = sites.Select(UniFiSiteResolver.CreateOption).OfType<UniFiSiteOption>().ToArray();

        // Assert
        Assert.Equal(
            [
                new UniFiSiteOption("Home", "default"),
                new UniFiSiteOption("second", "second"),
                new UniFiSiteOption("Unreferenced", unreferencedSiteId.ToString()),
                new UniFiSiteOption("00000000-0000-0000-0000-000000000004", "00000000-0000-0000-0000-000000000004")
            ],
            options);
    }

    [Fact]
    public void WhenEveryOfferedValueIsConfigured_ThenItResolvesTheSiteItWasOfferedFor()
    {
        // Arrange
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId, InternalReference = "office" },
            new() { Id = SecondSiteId, Name = "office" }
        ];
        var options = sites.Select(UniFiSiteResolver.CreateOption).OfType<UniFiSiteOption>().ToArray();

        // Act
        var resolved = options.Select(option => UniFiSiteResolver.TryResolve(sites, option.Value, out var site, out _) ? site.Id : (Guid?)null).ToArray();

        // Assert
        Assert.Equal(sites.Length, options.Length);
        Assert.Equal([FirstSiteId, SecondSiteId], resolved);
    }

    [Fact]
    public void WhenTheConfiguredSiteIsAnIdAndAnotherSiteHasItAsName_ThenTheNameWins()
    {
        // Arrange
        SiteOverview[] sites =
        [
            new() { Id = FirstSiteId },
            new() { Id = SecondSiteId, Name = FirstSiteId.ToString() }
        ];

        // Act
        var isResolved = UniFiSiteResolver.TryResolve(sites, FirstSiteId.ToString().ToUpperInvariant(), out var site, out _);

        // Assert
        Assert.True(isResolved);
        Assert.Equal(SecondSiteId, site.Id);
    }
}
