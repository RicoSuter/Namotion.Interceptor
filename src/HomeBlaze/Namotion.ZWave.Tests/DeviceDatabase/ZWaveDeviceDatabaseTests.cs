using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

public class ZWaveDeviceDatabaseTests
{
    [Fact]
    public void WhenLookingUpTheAeotecZStickGen5_ThenItsDescriptionIsFound()
    {
        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, new ZWaveFirmwareVersion(1, 2), out var description);

        // Assert
        Assert.True(found);
        Assert.Equal("ZW090", description!.Label);
        Assert.Equal("Z‐Stick Gen5 USB Controller", description.Description);
        Assert.Equal("AEON Labs", description.Manufacturer);
        Assert.Equal((0x0086, 0x0001, 0x005A), (description.ManufacturerId, description.ProductType, description.ProductId));
        Assert.Equal((new ZWaveFirmwareVersion(0, 0), new ZWaveFirmwareVersion(255, 255)), (description.FirmwareMin, description.FirmwareMax));
        Assert.StartsWith("Press and hold the Action Button", description.Reset);
        Assert.Equal(Uri.UriSchemeHttps, description.ManualUrl!.Scheme);
    }

    [Fact]
    public void WhenTheFirmwareIsUnknown_ThenTheProductStillMatches()
    {
        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, firmwareVersion: null, out var description);

        // Assert
        Assert.True(found);
        Assert.Equal("ZW090", description!.Label);
    }

    [Fact]
    public void WhenLookingUpTheSameProductTwice_ThenTheDescriptionsAreEqual()
    {
        // Act
        ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, null, out var first);
        ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, null, out var second);

        // Assert
        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first!.GetHashCode(), second!.GetHashCode());
    }

    [Theory]
    [InlineData(32, 32, "ZSE40 700")]
    [InlineData(1, 12, "ZSE40 700")]
    [InlineData(16, 9, "ZSE40")]
    public void WhenALabelIsConditional_ThenTheFirmwareDecides(byte major, byte minor, string expected)
    {
        // Arrange: the product of 0x027a/zse40.json
        const ushort productType = 0x2021;
        const ushort productId = 0x2101;

        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x027A, productType, productId, new ZWaveFirmwareVersion(major, minor), out var description);

        // Assert
        Assert.True(found);
        Assert.Equal(expected, description!.Label);
    }

    [Fact]
    public void WhenSeveralFilesMatch_ThenThePreferredOneWins()
    {
        // Arrange: 0x0330/heatit_z-push_button_8.json (0.0 to 255.255) comes first in the index and lists the same
        // product as the preferred 0x0330/ves-zw-wal-009.json (1.27 to 1.29).
        const ushort productType = 0x0300;
        const ushort productId = 0xA305;

        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0330, productType, productId, new ZWaveFirmwareVersion(1, 28), out var description);

        // Assert
        Assert.True(found);
        Assert.Equal("VES-ZW-WAL-009", description!.Label);
        Assert.Equal("Wall Controller - 8 Button", description.Description);
        Assert.Equal((new ZWaveFirmwareVersion(1, 27), new ZWaveFirmwareVersion(1, 29)), (description.FirmwareMin, description.FirmwareMax));
    }

    [Fact]
    public void WhenThePreferredFileDoesNotCoverTheFirmware_ThenTheOtherFileMatches()
    {
        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0330, 0x0300, 0xA305, new ZWaveFirmwareVersion(2, 0), out var description);

        // Assert
        Assert.True(found);
        Assert.Equal("Heatit Z-Push Button 8", description!.Label);
    }

    [Fact]
    public void WhenTheFirmwareIsUnknownAndSeveralFilesMatch_ThenThePreferredOneWins()
    {
        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0330, 0x0300, 0xA305, null, out var description);

        // Assert
        Assert.True(found);
        Assert.Equal("VES-ZW-WAL-009", description!.Label);
    }

    [Fact]
    public void WhenTheProductIsUnknown_ThenNothingIsFound()
    {
        // Act
        var found = ZWaveDeviceDatabase.TryFind(0xFFFE, 0xFFFE, 0xFFFE, new ZWaveFirmwareVersion(1, 0), out var description);

        // Assert
        Assert.False(found);
        Assert.Null(description);
    }

    [Theory]
    [InlineData(1, 3, false)]
    [InlineData(1, 4, true)]
    [InlineData(1, 8, true)]
    [InlineData(1, 9, false)]
    public void WhenTheFirmwareIsOutsideEveryRange_ThenNothingIsFound(byte major, byte minor, bool expected)
    {
        // Arrange: 0x0330/ves-zw-swi-002.json, the only file of the product, covers 1.4 to 1.8.
        const ushort productType = 0x0200;
        const ushort productId = 0xD00F;

        // Act
        var found = ZWaveDeviceDatabase.TryFind(0x0330, productType, productId, new ZWaveFirmwareVersion(major, minor), out var description);

        // Assert
        Assert.Equal(expected, found);
        Assert.Equal(expected ? "VES-ZW-SWI-002" : null, description?.Label);
    }

    [Fact]
    public void WhenACommentDependsOnTheSdkVersion_ThenOnlyAKnownMatchingVersionShowsIt()
    {
        // Arrange: 0x0000/700_800_series_controller.json warns about SDK versions before 7.17.2, from 7.19.1 to 7.21.3 and 7.22.0.

        // Act
        ZWaveDeviceDatabase.TryFind(0x0000, 0x0004, 0x0004, null, out var unknown);
        ZWaveDeviceDatabase.TryFind(0x0000, 0x0004, 0x0004, null, out var old, new ZWaveFirmwareVersion(7, 17, 1));
        ZWaveDeviceDatabase.TryFind(0x0000, 0x0004, 0x0004, null, out var fixedVersion, new ZWaveFirmwareVersion(7, 22, 1));

        // Assert
        Assert.Equal("700/800 Series", unknown!.Label);
        Assert.Empty(unknown.Comments);
        Assert.Equal(ZWaveDeviceCommentLevel.Warning, Assert.Single(old!.Comments).Level);
        Assert.Empty(fixedVersion!.Comments);
    }

    [Fact]
    public void WhenLookingUpAManufacturer_ThenItsNameIsFound()
    {
        // Act & Assert
        Assert.Equal("AEON Labs", ZWaveDeviceDatabase.GetManufacturerName(0x0086));
        Assert.Equal("Silicon Labs", ZWaveDeviceDatabase.GetManufacturerName(0x0000));
        Assert.Null(ZWaveDeviceDatabase.GetManufacturerName(0xFFFE));
    }

    [Fact]
    public void WhenManyThreadsLookUpAtOnce_ThenEveryLookupSucceeds()
    {
        // Act
        var results = Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(16)
            .Select(_ => ZWaveDeviceDatabase.TryFind(0x0086, 0x0001, 0x005A, null, out var description) && description.Label == "ZW090")
            .ToList();

        // Assert
        Assert.All(results, Assert.True);
    }

    [Fact]
    public void WhenLookingUpEveryProductOfTheIndex_ThenEachIsFound()
    {
        // Arrange
        var entries = ZWaveDeviceDatabase.Lookup.Entries;

        // Act
        var missing = entries
            .SelectMany(entry => entry.Products.Select(product => (entry, product.ProductType, product.ProductId)))
            .Where(item =>
                !ZWaveDeviceDatabase.TryFind(item.entry.ManufacturerId, item.ProductType, item.ProductId, null, out _) ||
                !ZWaveDeviceDatabase.TryFind(item.entry.ManufacturerId, item.ProductType, item.ProductId, item.entry.FirmwareMin, out _))
            .Select(item => item.entry.File)
            .ToList();

        // Assert
        Assert.True(entries.Length > 2000);
        Assert.Empty(missing);
    }

    [Fact]
    public void WhenEmbedded_ThenTheIndexIsSmall()
    {
        // Act
        using var stream = typeof(ZWaveDeviceDatabase).Assembly.GetManifestResourceStream("Namotion.ZWave.DeviceDatabase.devices.json.gz");

        // Assert
        Assert.NotNull(stream);
        Assert.InRange(stream.Length, 50_000, 400_000);
    }
}
