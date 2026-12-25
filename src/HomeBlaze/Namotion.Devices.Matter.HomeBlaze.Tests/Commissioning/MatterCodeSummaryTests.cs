using Namotion.Devices.Matter.Commissioning;
using Namotion.Devices.Matter.HomeBlaze.Commissioning;
using Namotion.Matter;

namespace Namotion.Devices.Matter.HomeBlaze.Tests.Commissioning;

public class MatterCodeSummaryTests
{
    private static MatterOnboardingPayload CreatePayload(MatterDiscoveryCapabilities? capabilities, ushort? vendorId = 0xFFF1, ushort? productId = 0x8000)
        => new(20202021, 3840, null, vendorId, productId, capabilities);

    [Theory]
    [InlineData(MatterDiscoveryCapabilities.OnNetwork, true, "The device can be found on the network. The Matter server searches it on the network.")]
    [InlineData(MatterDiscoveryCapabilities.OnNetwork | MatterDiscoveryCapabilities.Bluetooth, false, "The device can be found over Bluetooth or on the network. The Matter server searches it over Bluetooth and on the network.")]
    [InlineData(MatterDiscoveryCapabilities.Bluetooth, false, "The device can be found over Bluetooth. The Matter server searches it over Bluetooth and on the network.")]
    public void WhenCodeIsAQrCode_ThenSummaryNamesItsMethodAndTheSearch(MatterDiscoveryCapabilities capabilities, bool networkOnly, string expectedMethod)
    {
        // Arrange
        var plan = new MatterCommissioningPlan(networkOnly, capabilities, ProblemKind: null, Problem: null, [CreatePayload(capabilities)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Equal("Vendor ID 0xFFF1, product ID 0x8000", summary.Identity);
        Assert.Equal(expectedMethod, summary.Method);
    }

    [Fact]
    public void WhenCodeIsAManualCode_ThenSummarySaysTheMethodIsUnknown()
    {
        // Arrange
        var plan = new MatterCommissioningPlan(NetworkOnly: false, Capabilities: null, ProblemKind: null, Problem: null, [CreatePayload(null, vendorId: null, productId: null)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Null(summary.Identity);
        Assert.Equal("The code does not say how the device can be found. The Matter server searches it over Bluetooth and on the network.", summary.Method);
    }

    [Fact]
    public void WhenPlanHasAProblem_ThenSummaryNamesNoSearch()
    {
        // Arrange
        var plan = new MatterCommissioningPlan(NetworkOnly: false, MatterDiscoveryCapabilities.Bluetooth, MatterCommissioningProblem.CredentialsMissing, Problem: "Set them first.", [CreatePayload(MatterDiscoveryCapabilities.Bluetooth)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Equal("The device can be found over Bluetooth.", summary.Method);
    }

    [Theory]
    [InlineData(MatterDiscoveryCapabilities.SoftAccessPoint, "The code names only the device's own Wi-Fi access point, which the Matter server does not use. The Matter server searches it on the network.")]
    [InlineData(MatterDiscoveryCapabilities.None, "The code does not say how the device can be found. The Matter server searches it on the network.")]
    public void WhenCodeNamesNeitherBluetoothNorTheNetwork_ThenSummarySaysWhatItNamesAndThatTheNetworkIsSearched(MatterDiscoveryCapabilities capabilities, string expectedMethod)
    {
        // Arrange
        var plan = new MatterCommissioningPlan(NetworkOnly: true, capabilities, ProblemKind: null, Problem: null, [CreatePayload(capabilities)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Equal(expectedMethod, summary.Method);
    }

    [Fact]
    public void WhenCodeHoldsSeveralDevices_ThenSummarySaysHowMany()
    {
        // Arrange
        var plan = new MatterCommissioningPlan(NetworkOnly: true, MatterDiscoveryCapabilities.OnNetwork, ProblemKind: null, Problem: null,
            [CreatePayload(MatterDiscoveryCapabilities.OnNetwork), CreatePayload(MatterDiscoveryCapabilities.OnNetwork, productId: 0x8001)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Equal("The code holds 2 devices.", summary.Identity);
    }

    [Fact]
    public void WhenCodeStatesOnlyTheVendor_ThenSummaryNamesOnlyTheVendor()
    {
        // Arrange
        var plan = new MatterCommissioningPlan(NetworkOnly: true, Capabilities: null, ProblemKind: null, Problem: null, [CreatePayload(null, productId: null)]);

        // Act
        var summary = MatterCodeSummary.Create(plan);

        // Assert
        Assert.Equal("Vendor ID 0xFFF1", summary.Identity);
    }
}
