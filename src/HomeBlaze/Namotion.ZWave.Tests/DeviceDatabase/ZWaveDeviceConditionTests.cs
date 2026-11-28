using System.Text.Json;
using System.Text.Json.Nodes;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Tests.DeviceDatabase;

public class ZWaveDeviceConditionTests
{
    [Theory]
    [InlineData("firmwareVersion >= 32.32 || firmwareVersion >= 1.10 && firmwareVersion < 16.9", "1.12", true)]
    [InlineData("firmwareVersion >= 32.32 || firmwareVersion >= 1.10 && firmwareVersion < 16.9", "16.9", false)]
    [InlineData("firmwareVersion >= 32.32 || firmwareVersion >= 1.10 && firmwareVersion < 16.9", "32.32", true)]
    [InlineData("firmwareVersion === 1.31", "1.31", true)]
    [InlineData("firmwareVersion !== 1.31", "1.31", false)]
    [InlineData("firmwareVersion <= 2.0", "1.255", true)]
    [InlineData("(firmwareVersion < 2.0 || firmwareVersion > 5.0) && productId === 0x005a", "6.0", true)]
    public void WhenEvaluatingAFirmwareCondition_ThenVersionsCompareNumerically(string condition, string firmware, bool expected)
    {
        // Arrange
        ZWaveVersion.TryParse(firmware, out var version);
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0001, 0x005A, version, SdkVersion: null);

        // Act
        var result = ZWaveDeviceCondition.Parse(condition).Evaluate(context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("productId === 0x89d1", true)]
    [InlineData("productType === 0x0001 && productId === 0x89D1", true)]
    [InlineData("manufacturerId === 0x0086", true)]
    [InlineData("productType === 2", false)]
    public void WhenEvaluatingAProductCondition_ThenIdsCompareAsNumbers(string condition, bool expected)
    {
        // Arrange
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0001, 0x89D1, FirmwareVersion: null, SdkVersion: null);

        // Act
        var result = ZWaveDeviceCondition.Parse(condition).Evaluate(context);

        // Assert
        Assert.Equal(expected, result);
    }

    /// <summary>
    /// One real condition of the zwave-js device database for each of its shapes, with the literals replaced by placeholders.
    /// </summary>
    [Theory]
    [InlineData("firmwareVersion < 0.11", "0.10", "7.0", true)]
    [InlineData("firmwareVersion >= 0.11", "0.10", "7.0", false)]
    [InlineData("firmwareVersion <= 0.2", "0.2", "7.0", true)]
    [InlineData("firmwareVersion >= 10.20 || firmwareVersion >= 2.10 && firmwareVersion < 10.0", "2.9", "7.0", false)]
    [InlineData("firmwareVersion >= 10.20 || firmwareVersion >= 2.20 && firmwareVersion < 3.0 || firmwareVersion >= 3.10", "3.9", "7.0", false)]
    [InlineData("firmwareVersion >= 1.10 && firmwareVersion <= 1.12", "1.12", "7.0", true)]
    [InlineData("firmwareVersion >= 1.10 && firmwareVersion < 16.9", "1.9", "7.0", false)]
    [InlineData("firmwareVersion >= 1.11 && firmwareVersion < 2.0 || firmwareVersion >= 2.11 && firmwareVersion < 3.0 || firmwareVersion >= 3.10", "2.11", "7.0", true)]
    [InlineData("firmwareVersion < 1.20 || firmwareVersion >= 2.0", "1.20", "7.0", false)]
    [InlineData("firmwareVersion === 1.2.1", "1.2.1", "7.0", true)]
    [InlineData("firmwareVersion >= 1.5 && firmwareVersion < 3.0 || firmwareVersion === 20.15", "20.15", "7.0", true)]
    [InlineData("firmwareVersion > 1.6 && firmwareVersion <= 1.9", "1.6", "7.0", false)]
    [InlineData("firmwareVersion === 1.8 || firmwareVersion === 1.9 || firmwareVersion >= 1.13", "1.10", "7.0", false)]
    [InlineData("firmwareVersion !== 20.16", "20.16", "7.0", false)]
    [InlineData("firmwareVersion >= 2.0 && firmwareVersion < 10.0 || firmwareVersion >= 10.20", "10.10", "7.0", false)]
    [InlineData("firmwareVersion <= 2.255 || firmwareVersion >= 20.15", "2.255", "7.0", true)]
    [InlineData("firmwareVersion === 25.25 || firmwareVersion === 26.26", "26.26", "7.0", true)]
    [InlineData("firmwareVersion >= 3.0 || firmwareVersion === 20.14", "2.99", "7.0", false)]
    [InlineData("productId === 0x0202", "1.0", "7.0", false)]
    [InlineData("productType === 0x0002 && productId === 0x005f", "1.0", "7.0", true)]
    [InlineData("productType === 0x0021", "1.0", "7.0", false)]
    [InlineData("sdkVersion < 7.17.2", "1.0", "7.17.1", true)]
    [InlineData("sdkVersion >= 7.19.1 && sdkVersion <= 7.21.3", "1.0", "7.21.3", true)]
    [InlineData("sdkVersion === 7.22.0", "1.0", "7.22", true)]
    public void WhenEvaluatingAShapeOfTheDatabase_ThenItHasTheExpectedResult(string condition, string firmware, string sdk, bool expected)
    {
        // Arrange
        ZWaveVersion.TryParse(firmware, out var firmwareVersion);
        ZWaveVersion.TryParse(sdk, out var sdkVersion);
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0002, 0x005F, firmwareVersion, sdkVersion);

        // Act
        var result = ZWaveDeviceCondition.Parse(condition).Evaluate(context);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("sdkVersion >= 7.0")]
    [InlineData("firmwareVersion >= 1.0")]
    public void WhenAValueIsUnknown_ThenTheComparisonIsFalse(string condition)
    {
        // Arrange
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0001, 0x005A, FirmwareVersion: null, SdkVersion: null);

        // Act
        var result = ZWaveDeviceCondition.Parse(condition).Evaluate(context);

        // Assert
        Assert.False(result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("firmwareVersion")]
    [InlineData("firmwareVersion >= ")]
    [InlineData("firmwareVersion = 1.0")]
    [InlineData("color === 1")]
    [InlineData("firmwareVersion >= 1.0 &&")]
    [InlineData("(firmwareVersion >= 1.0")]
    [InlineData("firmwareVersion >= 1.0 garbage")]
    [InlineData("productId >= 1.31")]
    [InlineData("productId === 0x10000")]
    [InlineData("productId === 0x")]
    [InlineData("firmwareVersion === 1")]
    [InlineData("sdkVersion >= 7")]
    [InlineData("firmwareVersion >= 1.08")]
    [InlineData("firmwareVersion < 01.10")]
    [InlineData("firmwareVersion < 1.2\0")]
    public void WhenAConditionIsInvalid_ThenParsingFails(string condition)
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => ZWaveDeviceCondition.Parse(condition));
    }

    [Fact]
    public void WhenParenthesesNestDeeperThanTheLimit_ThenParsingFails()
    {
        // Arrange
        var allowed = new string('(', 32) + "firmwareVersion >= 1.0" + new string(')', 32);
        var tooDeep = new string('(', 33) + "firmwareVersion >= 1.0" + new string(')', 33);
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0001, 0x005A, new ZWaveVersion(1, 0), SdkVersion: null);

        // Act
        var result = ZWaveDeviceCondition.Parse(allowed).Evaluate(context);
        var exception = Record.Exception(() => ZWaveDeviceCondition.Parse(tooDeep));

        // Assert
        Assert.True(result);
        Assert.IsType<FormatException>(exception);
    }

    [Fact]
    public void WhenAConditionIsLongerThanTheLimit_ThenParsingFails()
    {
        // Arrange
        var condition = "firmwareVersion >= 1.0" + new string(' ', 1000);

        // Act & Assert
        Assert.Throws<FormatException>(() => ZWaveDeviceCondition.Parse(condition));
    }

    [Fact]
    public void WhenAConditionChainsManyOperands_ThenEveryOperandIsEvaluated()
    {
        // Arrange
        var condition = string.Join(" || ", Enumerable.Range(1, 16).Select(minor => $"firmwareVersion === 1.{minor} && productId === 0x005a"));
        var context = new ZWaveDeviceConditionContext(0x0086, 0x0001, 0x005A, new ZWaveVersion(1, 16), SdkVersion: null);

        // Act
        var result = ZWaveDeviceCondition.Parse(condition).Evaluate(context);

        // Assert
        Assert.True(condition.Length <= 1000);
        Assert.True(result);
    }

    [ZWaveJsConfigFact]
    public void WhenParsingEveryConditionOfTheDeviceDatabase_ThenAllParse()
    {
        // Arrange
        var devicesDirectory = Path.Combine(ZWaveJsConfigFactAttribute.ConfigDirectory!, "devices");
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var conditions = Directory.EnumerateFiles(devicesDirectory, "*.json", SearchOption.AllDirectories)
            .SelectMany(path => FindConditions(JsonNode.Parse(File.ReadAllText(path), documentOptions: options)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Act
        var failures = conditions
            .Where(condition => Record.Exception(() => ZWaveDeviceCondition.Parse(condition)) is not null)
            .ToList();

        // Assert
        Assert.NotEmpty(conditions);
        Assert.Empty(failures);
    }

    private static IEnumerable<string> FindConditions(JsonNode? node) => node switch
    {
        JsonObject jsonObject => jsonObject.SelectMany(pair => pair.Key == "$if" && pair.Value is JsonValue value
            ? [value.GetValue<string>()]
            : FindConditions(pair.Value)),
        JsonArray array => array.SelectMany(FindConditions),
        _ => []
    };
}
