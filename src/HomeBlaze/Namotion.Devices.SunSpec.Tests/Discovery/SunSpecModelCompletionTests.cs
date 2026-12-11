using Namotion.Devices.SunSpec.Definitions;
using Namotion.Devices.SunSpec.Discovery;
using Namotion.Devices.SunSpec.Models;
using Namotion.Devices.SunSpec.Tests.Models;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace Namotion.Devices.SunSpec.Tests.Discovery;

public class SunSpecModelCompletionTests
{
    private const int ModelAddress = 40002;

    [Fact]
    public void WhenTheModelHasItsFullLength_ThenNoPropertyIsUnavailable()
    {
        // Arrange
        var model = TestRoot.Attach(new SunSpecBasicSettings(ModelAddress, 30));

        // Act
        var unavailable = SunSpecDiscovery.GetUnavailableProperties(model);

        // Assert
        Assert.Empty(unavailable);
    }

    [Fact]
    public void WhenAScaleFactorIsBeyondTheReportedLength_ThenThePropertiesItScalesAreUnavailableToo()
    {
        // Arrange: model 121 is 30 registers long; at 29 its last point, ECPNomHz_SF, is missing.
        var model = TestRoot.Attach(new SunSpecBasicSettings(ModelAddress, 29));

        // Act
        var unavailable = SunSpecDiscovery.GetUnavailableProperties(model);

        // Assert
        Assert.Equal(2, unavailable.Count);
        Assert.Contains(new PropertyReference(model, nameof(SunSpecBasicSettings.ECPNomHz_SF)), unavailable);
        Assert.Contains(new PropertyReference(model, nameof(SunSpecBasicSettings.ECPNomHz)), unavailable);
    }

    [Fact]
    public void WhenAGroupPointIsScaledByAnUnavailableScaleFactor_ThenItIsUnavailable()
    {
        // Arrange: registers ID, L, W, W_SF, N, A_SF, channel[0].A, channel[1].A; the model reports a length that ends before A_SF.
        var definition = SunSpecDynamicModelTests.ParseDefinition();
        var model = new SunSpecDynamicModel(definition, ModelAddress, 3);
        ((ISunSpecGroupOwner)model).UpdateGroups(SunSpecLayout.Resolve(definition, ModelAddress, [64999, 6, 1500, 0, 2, 0xFFFF, 10, 20]));
        TestRoot.Attach(model);
        model.EnsureProperties();
        var channels = (SunSpecDynamicGroup[])model.TryGetRegisteredSubject()!.TryGetProperty("Channel")!.GetValue()!;

        // Act
        var unavailable = SunSpecDiscovery.GetUnavailableProperties(model);

        // Assert
        Assert.Equal(3, unavailable.Count);
        Assert.Contains(new PropertyReference(model, "A_SF"), unavailable);
        Assert.All(channels, channel => Assert.Contains(new PropertyReference(channel, "A"), unavailable));
    }

    [Fact]
    public void WhenTheModelIdRegisterHoldsAPreviousPoll_ThenTheDiscoveredModelIdReplacesIt()
    {
        // Arrange
        var model = TestRoot.Attach(new SunSpecBasicSettings(ModelAddress, 30));
        model.ModelIdRegister = 122;

        // Act
        SunSpecDiscovery.ApplyDiscoveredModelId(model, new object());

        // Assert
        Assert.Equal((ushort)121, model.ModelIdRegister);
    }

    [Theory]
    [InlineData(new[] { 1 }, new[] { 1 }, new int[0], null)]
    [InlineData(new[] { 1 }, new int[0], new int[0], "No SunSpec unit found")]
    [InlineData(new[] { 1 }, new int[0], new[] { 1 }, "No SunSpec unit found: no \"SunS\" marker at 40000")]
    [InlineData(new[] { 1, 2 }, new[] { 1 }, new int[0], "Unit 2 not found")]
    [InlineData(new[] { 1, 2 }, new[] { 1 }, new[] { 2 }, "Unit 2 not found: no \"SunS\" marker at 40000")]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1 }, new int[0], "Units 2, 3 not found")]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1 }, new[] { 3 }, "Units 2, 3 not found: no \"SunS\" marker at 40000 for unit 3")]
    [InlineData(new[] { 1, 2, 3, 4 }, new[] { 1 }, new[] { 2, 4 }, "Units 2, 3, 4 not found: no \"SunS\" marker at 40000 for units 2, 4")]
    public void WhenUnitsAreDiscovered_ThenTheStatusMessageNamesTheMissingOnes(int[] configured, int[] found, int[] withoutMarker, string? expected)
    {
        // Arrange
        var unitIds = configured.Select(unitId => (byte)unitId).ToArray();
        var units = found.ToDictionary(unitId => unitId, unitId => new SunSpecUnit((byte)unitId));
        var missingMarkerCauses = withoutMarker.ToDictionary(unitId => (byte)unitId, _ => "no \"SunS\" marker at 40000");

        // Act
        var message = SunSpecDiscoveryStatus.GetStatusMessage(unitIds, units, missingMarkerCauses);

        // Assert
        Assert.Equal(expected, message);
    }

    [Fact]
    public void WhenMissingUnitsHaveDifferentMarkerCauses_ThenTheStatusMessageNamesEachCauseWithItsUnits()
    {
        // Arrange
        byte[] unitIds = [1, 2, 3, 4];
        var units = new Dictionary<int, SunSpecUnit> { [1] = new SunSpecUnit(1) };
        var missingMarkerCauses = new Dictionary<byte, string>
        {
            [2] = "no \"SunS\" marker at 40000",
            [3] = "no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)",
            [4] = "no \"SunS\" marker at 40000"
        };

        // Act
        var message = SunSpecDiscoveryStatus.GetStatusMessage(unitIds, units, missingMarkerCauses);

        // Assert
        Assert.Equal(
            "Units 2, 3, 4 not found: no \"SunS\" marker at 40000 for units 2, 4; no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected) for unit 3",
            message);
    }
}
