extern alias ZWaveGenerator;

using System.IO.Compression;
using System.Text.Json;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.Tests.DeviceDatabase;
using ZWaveGenerator::Namotion.ZWave.Generator.DeviceDatabase;

namespace Namotion.ZWave.Tests.Generator;

public sealed class DeviceIndexBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "zwave-device-index-" + Guid.NewGuid().ToString("N"));

    public DeviceIndexBuilderTests()
    {
        Write("manufacturers.json", """
            {
                "0x0086": "AEON Labs", // A comment, as in the real file
                "0x027a": "Zooz",
            }
            """);
        Write("devices/templates/master_template.json", """
            {
                "default_metadata": { "reset": "Hold the button.", "manual": "https://example.com/master" },
                "old_firmware_comment": { "level": "warning", "text": "Old firmware." }
            }
            """);
        Write("devices/0x0086/templates/aeotec.json", """{ "metadata": { "$import": "~/templates/master_template.json#default_metadata", "inclusion": "Press once." } }""");
        Write("devices/0x0086/stick.json", """
            {
                // A comment, as in the real files
                "manufacturer": "AEON Labs",
                "manufacturerId": "0x0086",
                "label": "ZW090",
                "description": "Z-Stick",
                "devices": [{ "productType": "0x0001", "productId": "0x005a" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "metadata": { "$import": "templates/aeotec.json#metadata", "manual": "https://example.com/stick", },
            }
            """);
        Write("devices/0x027a/sensor.json", """
            {
                "manufacturer": "Zooz",
                "manufacturerId": "0x027a",
                "label": [{ "$if": "firmwareVersion >= 32.32", "value": "ZSE40 700" }, "ZSE40"],
                "description": "4-in-1 Sensor",
                "devices": [{ "productType": "0x2021", "productId": "0x2101" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "preferred": true,
                "metadata": { "comments": [{ "$if": "firmwareVersion < 1.5", "level": "warning", "text": "Old firmware." }] }
            }
            """);
    }

    [Fact]
    public void WhenBuildingTheIndex_ThenImportsAreResolved()
    {
        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");
        var stick = index.Devices.Single(device => device.File == "0x0086/stick.json");

        // Assert
        Assert.Equal(1, index.FormatVersion);
        Assert.Equal(0x0086, stick.ManufacturerId);
        Assert.Equal([(1, 0x5A)], stick.Products.Select(product => ((int)product.ProductType, (int)product.ProductId)));
        Assert.Equal("Press once.", stick.Inclusion.Single().Value);
        Assert.Equal("Hold the button.", stick.Reset.Single().Value);
        Assert.Equal("https://example.com/stick", stick.Manual.Single().Value);
        Assert.Empty(stick.WakeUp);
        Assert.False(stick.Preferred);
    }

    [Theory]
    [InlineData(""" "inclusion": "Local.", "$import": "templates/aeotec.json#metadata" """, "Press once.")]
    [InlineData(""" "$import": "templates/aeotec.json#metadata", "inclusion": "Local." """, "Local.")]
    public void WhenAPropertyIsBesideAnImport_ThenTheLaterOneWins(string metadata, string expected)
    {
        // Arrange
        Write("devices/0x0086/order.json", $$"""
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "L", "description": "D",
                "devices": [{ "productType": "0x0001", "productId": "0x0004" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "metadata": { {{metadata}} }
            }
            """);

        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");

        // Assert
        var device = index.Devices.Single(device => device.File == "0x0086/order.json");
        Assert.Equal(expected, device.Inclusion.Single().Value);
        Assert.Equal("Hold the button.", device.Reset.Single().Value);
    }

    [Fact]
    public void WhenAListItemImports_ThenTheImportIsResolvedBesideItsCondition()
    {
        // Arrange
        Write("devices/0x0086/commented.json", """
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "L", "description": "D",
                "devices": [{ "productType": "0x0001", "productId": "0x0006" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "metadata": { "comments": [{ "$if": "firmwareVersion < 1.5", "$import": "~/templates/master_template.json#old_firmware_comment" }] }
            }
            """);

        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");

        // Assert
        var comment = index.Devices.Single(device => device.File == "0x0086/commented.json").Comments.Single();
        Assert.Equal(("firmwareVersion < 1.5", "warning", "Old firmware."), (comment.If, comment.Level, comment.Text));
    }

    [Fact]
    public void WhenBuildingTheIndexTwice_ThenTheBytesAreIdenticalWithAnUnknownOperatingSystem()
    {
        // Act
        var first = DeviceIndexBuilder.Serialize(DeviceIndexBuilder.Build(_root, "test"));
        var second = DeviceIndexBuilder.Serialize(DeviceIndexBuilder.Build(_root, "test"));

        // Assert
        Assert.Equal(first, second);
        Assert.Equal((0x1F, 0x8B), (first[0], first[1]));
        Assert.Equal(0xFF, first[9]);
    }

    [Fact]
    public void WhenTheLibraryReadsTheSerializedIndex_ThenItGetsTheBuiltEntriesWithTheirVariantsInOrder()
    {
        // Arrange
        var bytes = DeviceIndexBuilder.Serialize(DeviceIndexBuilder.Build(_root, "test"));

        // Act
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        var index = JsonSerializer.Deserialize(gzip, ZWaveDeviceIndexJsonContext.Default.ZWaveDeviceIndex)!;

        // Assert
        Assert.Equal(("test", 1), (index.Source, index.FormatVersion));
        Assert.Equal([(0x0086, "AEON Labs"), (0x027A, "Zooz")], index.Manufacturers.Select(manufacturer => ((int)manufacturer.Id, manufacturer.Name)));
        Assert.Equal(["0x0086/stick.json", "0x027a/sensor.json"], index.Devices.Select(device => device.File));
        var sensor = index.Devices[1];
        Assert.Equal((0x2021, 0x2101), ((int)sensor.Products.Single().ProductType, (int)sensor.Products.Single().ProductId));
        Assert.Equal([("firmwareVersion >= 32.32", "ZSE40 700"), (null, "ZSE40")], sensor.Label.Select(variant => (variant.If, variant.Value)));
        Assert.Equal(("firmwareVersion < 1.5", "warning", "Old firmware."), (sensor.Comments.Single().If, sensor.Comments.Single().Level, sensor.Comments.Single().Text));
        Assert.True(sensor.Preferred);
        Assert.False(index.Devices[0].Preferred);
        Assert.Empty(sensor.Inclusion);
    }

    [Fact]
    public void WhenATextIsEmpty_ThenItIsLeftOutUnlessAConditionalVariantSelectsIt()
    {
        // Arrange: zwave-js drops an empty text, also when it is the variant that applies.
        Write("devices/0x0086/empty.json", """
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "L", "description": "",
                "devices": [{ "productType": "0x0001", "productId": "0x0005" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "metadata": {
                    "inclusion": "",
                    "exclusion": [{ "$if": "firmwareVersion >= 2.0", "value": "" }, "Old."],
                    "reset": [{ "$if": "firmwareVersion >= 2.0", "value": "New." }, ""]
                }
            }
            """);

        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");

        // Assert
        var device = index.Devices.Single(device => device.File == "0x0086/empty.json");
        Assert.Empty(device.Description);
        Assert.Empty(device.Inclusion);
        Assert.Equal([("firmwareVersion >= 2.0", ""), (null, "Old.")], device.Exclusion.Select(variant => (variant.If, variant.Value)));
        Assert.Equal([("firmwareVersion >= 2.0", "New.")], device.Reset.Select(variant => (variant.If, variant.Value)));
    }

    [Fact]
    public void WhenAnUnusedPropertyImportsWithASelector_ThenTheIndexIsBuilt()
    {
        // Arrange
        Write("devices/0x0086/switch.json", """
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "Switch", "description": "D",
                "devices": [{ "productType": "0x0001", "productId": "0x0003" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "paramInformation": [{ "#": "1", "label": "One" }, { "#": "2", "$import": "#paramInformation/1" }]
            }
            """);

        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");

        // Assert
        Assert.Equal("Switch", index.Devices.Single(device => device.File == "0x0086/switch.json").Label.Single().Value);
    }

    [Fact]
    public void WhenTheDevicesFolderHoldsTheIndexesOfZWaveJs_ThenTheyAreSkipped()
    {
        // Arrange: zwave-js writes these into a checkout it ran in.
        Write("devices/index.json", """[{ "manufacturerId": "0x0086", "filename": "0x0086/stick.json" }]""");
        Write("devices/fulltext_index.json", """[{ "label": "ZW090" }]""");

        // Act
        var index = DeviceIndexBuilder.Build(_root, "test");

        // Assert
        Assert.Equal(["0x0086/stick.json", "0x027a/sensor.json"], index.Devices.Select(device => device.File));
    }

    [Theory]
    [InlineData(""" "label": [{ "$if": "color === 1", "value": "X" }, "Y"] """, "color")]
    [InlineData(""" "metadata": { "$import": "templates/missing.json#metadata" } """, "missing.json")]
    [InlineData(""" "label": [{ "$if": "firmwareVersion >= 1.0", "value": "X" }, "Y", "Z"] """, "label")]
    [InlineData(""" "description": "Again" """, "description")]
    [InlineData(""" "metadata": { "$import": "templates/\u0000.json#metadata" } """, "no valid path")]
    [InlineData(""" "metadata": { "$import": 5 } """, "import")]
    [InlineData(""" "label": "L", "metadata": { "comments": { "level": "critical", "text": "T" } } """, "critical")]
    [InlineData(""" "label": [{ "$if": "firmwareVersion >= 2.0", "value": "" }, "L"] """, "empty label")]
    public void WhenADeviceFileIsInvalid_ThenBuildingFailsNamingTheProblem(string property, string expected)
    {
        // Arrange
        Write("devices/0x0086/broken.json", $$"""
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "description": "D",
                "devices": [{ "productType": "0x0001", "productId": "0x0001" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                {{property}}
            }
            """);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => DeviceIndexBuilder.Build(_root, "test"));
        Assert.Contains("broken.json", exception.Message);
        Assert.Contains(expected, exception.Message);
    }

    [Theory]
    [InlineData(""" "devices": [null], "firmwareVersion": { "min": "0.0", "max": "255.255" } """, "devices")]
    [InlineData(""" "devices": [{ "productType": "0x0001", "productId": "0x10000" }], "firmwareVersion": { "min": "0.0", "max": "255.255" } """, "0x10000")]
    [InlineData(""" "devices": [{ "productType": "0x0001", "productId": "0x0001" }], "firmwareVersion": { "min": "0.0", "max": "1.256" } """, "1.256")]
    public void WhenAProductOrFirmwareRangeIsInvalid_ThenBuildingFailsNamingTheProblem(string properties, string expected)
    {
        // Arrange
        Write("devices/0x0086/broken.json", $$"""
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "L", "description": "D",
                {{properties}}
            }
            """);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => DeviceIndexBuilder.Build(_root, "test"));
        Assert.Contains("broken.json", exception.Message);
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public void WhenTwoManufacturerKeysNameTheSameId_ThenBuildingFails()
    {
        // Arrange
        Write("manufacturers.json", """{ "0x1": "One", "0x0001": "Again" }""");

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => DeviceIndexBuilder.Build(_root, "test"));
        Assert.Contains("manufacturers.json", exception.Message);
        Assert.Contains("0x0001", exception.Message);
    }

    [Fact]
    public void WhenTemplatesImportEachOther_ThenACycleFails()
    {
        // Arrange
        Write("devices/templates/a.json", """{ "x": { "$import": "#y" }, "y": { "$import": "#x" } }""");
        Write("devices/0x0086/cycle.json", """
            {
                "manufacturer": "AEON Labs", "manufacturerId": "0x0086", "label": "L", "description": "D",
                "devices": [{ "productType": "0x0001", "productId": "0x0002" }],
                "firmwareVersion": { "min": "0.0", "max": "255.255" },
                "metadata": { "$import": "~/templates/a.json#x" }
            }
            """);

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => DeviceIndexBuilder.Build(_root, "test"));
        Assert.Contains("cycle", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [ZWaveJsConfigFact]
    public void WhenBuildingTheIndexOfTheRealDatabase_ThenEveryDeviceFileIsRead()
    {
        // Act
        var index = DeviceIndexBuilder.Build(ZWaveJsConfigFactAttribute.ConfigDirectory!, "test");

        // Assert
        var stick = index.Devices.Single(device => device.File == "0x0086/zw090.json");
        Assert.Equal("ZW090", stick.Label.Single().Value);
        Assert.Equal("Z\u2010Stick Gen5 USB Controller", stick.Description.Single().Value);
        Assert.StartsWith("Press and hold the Action Button", stick.Reset.Single().Value);
        Assert.Contains(stick.Products, product => product is { ProductType: 0x0001, ProductId: 0x005A });
        Assert.True(index.Devices.Count > 2000);
        Assert.Contains(index.Manufacturers, manufacturer => manufacturer is { Id: 0x0086, Name: "AEON Labs" });
    }

    [ZWaveJsConfigFact]
    public void WhenBuildingTheIndexFromTheZWaveJsClone_ThenTheJsonIsTheEmbeddedJson()
    {
        // Arrange: the gzip bytes depend on the zlib of the runtime, so the JSON is compared.
        var commit = EmbeddedDeviceIndex.Commit;

        // Act
        var bytes = DeviceIndexBuilder.Serialize(DeviceIndexBuilder.Build(ZWaveJsConfigFactAttribute.ConfigDirectory!, DeviceIndexBuilder.ZWaveJsSourcePrefix + commit));

        // Assert
        Assert.True(
            EmbeddedDeviceIndex.Json == EmbeddedDeviceIndex.Decompress(new MemoryStream(bytes)),
            $"The embedded device index was built from zwave-js {commit}, but the clone at {ZWaveJsConfigFactAttribute.ConfigDirectory} builds another one: check out {commit} or regenerate the index.");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, string content)
    {
        var fullPath = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
