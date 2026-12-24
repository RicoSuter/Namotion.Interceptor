using HomeBlaze.Energy.Blazor.Editing.Devices;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices;

public class DeviceSearchTests
{
    private static readonly DeviceValue[] Values =
    [
        new("/Devices/Grid/Power", "Main meter, power", Rank: 0),
        new("/Devices/Plug/Power", "Coffee machine, power", Rank: 2),
        new("/Virtual/Total", "Total, value", DeviceValue.OnlyWhenSearchedRank)
    ];

    [Theory]
    [InlineData(null, "/Devices/Grid/Power /Devices/Plug/Power")]
    [InlineData("POWER main", "/Devices/Grid/Power")]
    [InlineData("plug", "/Devices/Plug/Power")]
    [InlineData("total", "/Virtual/Total")]
    [InlineData("nothing", "")]
    [InlineData("/Offline/Power", "/Offline/Power")]
    [InlineData("/Devices/Plug/Power", "/Devices/Plug/Power")]
    [InlineData("/Devices", "/Devices /Devices/Grid/Power /Devices/Plug/Power")]
    public void WhenAnOwnerSearches_ThenNamesAndAddressesMatchAndAnAddressCanBeTyped(string? text, string expected)
    {
        // Act
        var found = DeviceSearch.Find(Values, text, []);

        // Assert
        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found);
    }

    [Fact]
    public void WhenAValueIsUsedAlready_ThenOnlyASearchOffersItAgain()
    {
        // Act
        var all = DeviceSearch.Find(Values, "", ["/Devices/Grid/Power"]);
        var searched = DeviceSearch.Find(Values, "main", ["/Devices/Grid/Power"]);

        // Assert
        Assert.Equal(["/Devices/Plug/Power"], all);
        Assert.Equal(["/Devices/Grid/Power"], searched);
    }
}
