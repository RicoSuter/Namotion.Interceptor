using System.IO.Compression;
using System.Text;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

public class ZWaveDeviceLookupTests
{
    [Fact]
    public void WhenAConditionUsesTheProduct_ThenTheLookedUpProductDecides()
    {
        // Arrange
        var lookup = ZWaveDeviceLookup.Create(Index(Entry(
            products: [new ZWaveDeviceIndexProduct(1, 1), new ZWaveDeviceIndexProduct(1, 2)],
            label: [new ZWaveDeviceIndexVariant("productId === 0x2", "Two"), new ZWaveDeviceIndexVariant(null, "One")])));

        // Act
        lookup.TryFind(Context(null, productId: 1), out var first);
        lookup.TryFind(Context(null, productId: 2), out var second);

        // Assert
        Assert.Equal(("One", "Two"), (first!.Label, second!.Label));
    }

    [Fact]
    public void WhenCommentsAreConditional_ThenOnlyTheHoldingOnesAreKeptInOrder()
    {
        // Arrange
        var lookup = ZWaveDeviceLookup.Create(Index(Entry(comments:
        [
            new ZWaveDeviceIndexComment(null, "info", "Always."),
            new ZWaveDeviceIndexComment("firmwareVersion < 2.0", "warning", "Old firmware."),
            new ZWaveDeviceIndexComment("firmwareVersion >= 2.0", "error", "New firmware."),
            new ZWaveDeviceIndexComment(null, "info", "Also always.")
        ])));

        // Act
        lookup.TryFind(Context(new ZWaveVersion(1, 0)), out var description);

        // Assert
        Assert.Equal(
            [
                new ZWaveDeviceComment(ZWaveDeviceCommentLevel.Info, "Always."),
                new ZWaveDeviceComment(ZWaveDeviceCommentLevel.Warning, "Old firmware."),
                new ZWaveDeviceComment(ZWaveDeviceCommentLevel.Info, "Also always.")
            ],
            description!.Comments.ToArray());
    }

    [Theory]
    [InlineData("https://example.com/manual.pdf")]
    [InlineData("http://example.com/manual.pdf")]
    public void WhenTheManualIsAWebLink_ThenItIsTheManualUrl(string manual)
    {
        // Arrange
        var lookup = ZWaveDeviceLookup.Create(Index(Entry(manual: [new ZWaveDeviceIndexVariant(null, manual)])));

        // Act
        lookup.TryFind(Context(null), out var description);

        // Assert
        Assert.Equal(manual, description!.ManualUrl?.AbsoluteUri);
    }

    [Theory]
    [InlineData("See the box")]
    [InlineData("/manual.pdf")]
    [InlineData("ftp://example.com/manual.pdf")]
    public void WhenTheManualIsNoWebLink_ThenLoadingFails(string manual)
    {
        // Arrange
        var index = Index(Entry(manual: [new ZWaveDeviceIndexVariant(null, manual)]));

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => ZWaveDeviceLookup.Create(index));
        Assert.Contains("a manual that is no http or https link", exception.Message);
    }

    [Fact]
    public void WhenAConditionalVariantIsEmpty_ThenLoadingFails()
    {
        // Arrange
        var index = Index(Entry(description: [new ZWaveDeviceIndexVariant("firmwareVersion >= 2.0", ""), new ZWaveDeviceIndexVariant(null, "Old device")]));

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => ZWaveDeviceLookup.Create(index));
        Assert.Contains("an empty description", exception.Message);
    }

    [Fact]
    public void WhenTheIndexOmitsListsAndDefaults_ThenTheyReadAsEmptyAndZero()
    {
        // Arrange: the serializer skips default values, so manufacturer 0x0000 has no id, and lists can be missing.
        const string json = """
            {
                "formatVersion": 1,
                "source": "test",
                "manufacturers": [{ "name": "Silicon Labs" }],
                "devices": [{
                    "file": "0x0000/controller.json",
                    "manufacturer": "Silicon Labs",
                    "products": [{ "productType": 1 }],
                    "firmwareMin": "0.0",
                    "firmwareMax": "255.255",
                    "label": [{ "value": "Controller" }]
                }]
            }
            """;

        // Act
        var lookup = ZWaveDeviceDatabase.Load(Compress(json));
        var found = lookup.TryFind(new ZWaveDeviceConditionContext(0x0000, 1, 0, null, null), out var description);

        // Assert
        Assert.Equal("Silicon Labs", lookup.GetManufacturerName(0x0000));
        Assert.True(found);
        Assert.Equal("Controller", description!.Label);
        Assert.Null(description.Description);
        Assert.Null(description.Inclusion);
        Assert.Null(description.ManualUrl);
        Assert.Empty(description.Comments);
        Assert.False(description.Comments.IsDefault);
    }

    [Theory]
    [InlineData("not json", "not valid gzip-compressed JSON")]
    [InlineData("""{ "formatVersion": 2, "source": "test", "manufacturers": [], "devices": [] }""", "format version 2")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [] }] }""", "no label")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [{ "value": "" }] }] }""", "an empty label")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [{ "if": "firmwareVersion >= 2.0", "value": "L" }] }] }""", "a label whose last variant is conditional")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "1.256", "label": [{ "value": "L" }] }] }""", "invalid firmware version '1.256'")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [{ "if": "color === 1", "value": "L" }] }] }""", "an invalid condition")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [{ "value": "L" }], "comments": [{ "level": "critical", "text": "T" }] }] }""", "an unknown comment level")]
    [InlineData("""{ "formatVersion": 1, "devices": [{ "file": "x.json", "manufacturer": "M", "firmwareMin": "0.0", "firmwareMax": "255.255", "label": [{ "value": "L" }], "comments": [{ "level": "info", "text": "" }] }] }""", "an empty comment")]
    public void WhenTheIndexIsInvalid_ThenLoadingFails(string json, string expected)
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => ZWaveDeviceDatabase.Load(Compress(json)));
        Assert.Contains(expected, exception.Message);
    }

    [Theory]
    [InlineData("""{"formatVersion":1,"devices":[null]}""")]
    [InlineData("""{"formatVersion":1,"manufacturers":[null]}""")]
    [InlineData("""{"formatVersion":1,"manufacturers":[{"id":1,"name":"A"},{"id":1,"name":"B"}]}""")]
    [InlineData("""{"formatVersion":1,"manufacturers":[{"id":1}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{}]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[null]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255"}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","products":[null],"firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}],"description":[null]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}],"wakeUp":[{"if":"firmwareVersion >= 1.0"}]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}],"manual":[null]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}],"comments":[null]}]}""")]
    [InlineData("""{"formatVersion":1,"devices":[{"file":"x.json","manufacturer":"M","firmwareMin":"0.0","firmwareMax":"255.255","label":[{"value":"L"}],"comments":[{"level":"info"}]}]}""")]
    public void WhenTheIndexHasMissingOrDuplicateValues_ThenLoadingFails(string json)
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => ZWaveDeviceDatabase.Load(Compress(json)));
    }

    [Fact]
    public void WhenTheStreamIsNoGzip_ThenLoadingFails()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => ZWaveDeviceDatabase.Load(new MemoryStream(Encoding.UTF8.GetBytes("plain text"))));
    }

    private static ZWaveDeviceConditionContext Context(ZWaveVersion? firmwareVersion, ushort productId = 1)
        => new(0x0001, 1, productId, firmwareVersion, null);

    private static ZWaveDeviceIndex Index(params ZWaveDeviceIndexEntry[] entries)
        => new(ZWaveDeviceIndex.CurrentFormatVersion, "test", [new ZWaveDeviceIndexManufacturer(0x0001, "Manufacturer")], entries);

    private static ZWaveDeviceIndexEntry Entry(
        IReadOnlyList<ZWaveDeviceIndexProduct>? products = null,
        IReadOnlyList<ZWaveDeviceIndexVariant>? label = null,
        IReadOnlyList<ZWaveDeviceIndexVariant>? description = null,
        IReadOnlyList<ZWaveDeviceIndexVariant>? manual = null,
        IReadOnlyList<ZWaveDeviceIndexComment>? comments = null)
        => new(
            "0x0001/device.json",
            0x0001,
            "Manufacturer",
            products ?? [new ZWaveDeviceIndexProduct(1, 1)],
            "0.0",
            "255.255",
            Preferred: false,
            label ?? [new ZWaveDeviceIndexVariant(null, "Device")],
            description ?? [],
            [],
            [],
            [],
            [],
            manual ?? [],
            comments ?? []);

    private static MemoryStream Compress(string json)
    {
        var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(json));
        }

        output.Position = 0;
        return output;
    }
}
