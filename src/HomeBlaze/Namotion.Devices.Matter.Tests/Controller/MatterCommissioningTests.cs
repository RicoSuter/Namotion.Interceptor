using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Commissioning;
using Namotion.Interceptor.Testing;
using Namotion.Matter;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Controller;

public class MatterCommissioningTests
{
    private static MatterServerInfo CreateServerInfo(bool bluetooth, bool wifi = false, bool thread = false)
        => new(15, 11, "test", wifi, thread, bluetooth);

    private static MatterOnboardingPayload CreatePayload(MatterDiscoveryCapabilities? capabilities)
        => new(20202021, 3840, null, 0xFFF1, 0x8000, capabilities);

    [Theory]
    [InlineData(MatterDiscoveryCapabilities.OnNetwork, true, true)]
    [InlineData(MatterDiscoveryCapabilities.OnNetwork | MatterDiscoveryCapabilities.Bluetooth, true, false)]
    [InlineData(MatterDiscoveryCapabilities.OnNetwork | MatterDiscoveryCapabilities.Bluetooth, false, true)]
    public void WhenCodeNamesTheNetwork_ThenCommissioningUsesBluetoothOnlyWhenBothAllowIt(MatterDiscoveryCapabilities capabilities, bool bluetooth, bool expectedNetworkOnly)
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(capabilities)], CreateServerInfo(bluetooth));

        // Assert
        Assert.Null(plan.ProblemKind);
        Assert.Null(plan.Problem);
        Assert.Equal(capabilities, plan.Capabilities);
        Assert.Equal(expectedNetworkOnly, plan.NetworkOnly);
    }

    [Theory]
    [InlineData(false, false, false, MatterCommissioningProblem.BluetoothNotAvailable)]
    [InlineData(false, true, true, MatterCommissioningProblem.BluetoothNotAvailable)]
    [InlineData(true, false, false, MatterCommissioningProblem.CredentialsMissing)]
    [InlineData(true, true, false, null)]
    [InlineData(true, false, true, null)]
    public void WhenCodeNamesOnlyBluetooth_ThenBluetoothAndCredentialsAreRequired(bool bluetooth, bool wifi, bool thread, MatterCommissioningProblem? expectedProblem)
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(MatterDiscoveryCapabilities.Bluetooth)], CreateServerInfo(bluetooth, wifi, thread));

        // Assert
        Assert.Equal(expectedProblem, plan.ProblemKind);
        Assert.Equal(expectedProblem is not null, plan.Problem is not null);
        Assert.False(plan.NetworkOnly);
    }

    [Theory]
    [InlineData(MatterDiscoveryCapabilities.SoftAccessPoint)]
    [InlineData(MatterDiscoveryCapabilities.None)]
    public void WhenCodeNamesNeitherBluetoothNorTheNetwork_ThenTheServerSearchesOnTheNetwork(MatterDiscoveryCapabilities capabilities)
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(capabilities)], CreateServerInfo(bluetooth: true));

        // Assert
        Assert.Null(plan.ProblemKind);
        Assert.Null(plan.Problem);
        Assert.True(plan.NetworkOnly);
        Assert.Equal(capabilities, plan.Capabilities);
    }

    [Fact]
    public void WhenCodeIsManual_ThenCapabilitiesAreUnknown()
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(null)], CreateServerInfo(bluetooth: false));

        // Assert
        Assert.Null(plan.ProblemKind);
        Assert.Null(plan.Problem);
        Assert.Null(plan.Capabilities);
        Assert.True(plan.NetworkOnly);
    }

    [Fact]
    public async Task WhenCommissioningFailsWithAReason_ThenOperationReportsItInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() switch
        {
            "parse_onboarding_payload" => new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021, ["short_discriminator"] = 15 },
            "commission_with_code" => throw new FakeMatterServerErrorException(new JsonObject
            {
                ["error_code"] = 1, ["details"] = "PASE failed", ["reason"] = "passcode-mismatch"
            }),
            _ => null
        };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.CommissionDeviceAsync("34970112332", CancellationToken.None));

        // Assert
        Assert.Equal("The device rejected the pairing code.", exception.Message);
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.False(request["args"]!["network_only"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WhenCodeCannotBeDecoded_ThenOperationSaysTheCodeIsNotValid()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "parse_onboarding_payload"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 8, ["details"] = "Invalid pairing code checksum" })
            : null;

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.CommissionDeviceAsync("12345678901", CancellationToken.None));

        // Assert
        Assert.Equal("The pairing code is not valid.", exception.Message);
    }

    [Theory]
    [InlineData(MatterCommissioningFailureReason.NotDiscovered, "No device found. Is it in pairing mode and on the same network?")]
    [InlineData(MatterCommissioningFailureReason.PasscodeMismatch, "The device rejected the pairing code.")]
    [InlineData(MatterCommissioningFailureReason.InvalidPayload, "The pairing code is not valid.")]
    [InlineData(MatterCommissioningFailureReason.AttestationRejected, "The device's certificates were not accepted.")]
    [InlineData(MatterCommissioningFailureReason.Timeout, "The device did not respond in time.")]
    [InlineData(MatterCommissioningFailureReason.Other, "The device could not be added.")]
    public void WhenCommissioningFails_ThenTheReasonIsExplainedInPlainWords(MatterCommissioningFailureReason reason, string expected)
    {
        // Arrange
        var exception = new MatterException(MatterErrorCode.NodeCommissionFailed, "technical details", commissioningFailureReason: reason);

        // Act
        var message = MatterCommissioning.GetFailureMessage(exception, searchedBluetooth: false);

        // Assert
        Assert.Equal(expected, message);
    }

    [Fact]
    public async Task WhenServerWithoutBluetoothFindsNoDevice_ThenTheMessageNamesOnlyTheNetwork()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        var serverInfo = FakeMatterServer.CreateServerInfo(schemaVersion: 15, minSupportedSchemaVersion: 11);
        serverInfo["bluetooth_enabled"] = false;
        await session.Server.SendEventAsync("server_info_updated", serverInfo);
        await AsyncTestHelpers.WaitUntilAsync(() => session.Controller.IsBluetoothEnabled == false);
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "commission_with_code"
            ? throw new FakeMatterServerErrorException(new JsonObject
            {
                ["error_code"] = 1, ["details"] = "No device discovered", ["reason"] = "not-discovered"
            })
            : null;

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.CommissionAsync("34970112332", networkOnly: false, CancellationToken.None));

        // Assert
        Assert.Equal("No device found. Is it in pairing mode and on the same network?", exception.Message);
    }

    [Fact]
    public async Task WhenBluetoothSearchFindsNoDevice_ThenTheMessageAlsoNamesTheBluetoothAdapter()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() switch
        {
            "parse_onboarding_payload" => new JsonObject { ["type"] = "manual", ["setup_pin_code"] = 20202021, ["short_discriminator"] = 15 },
            "commission_with_code" => throw new FakeMatterServerErrorException(new JsonObject
            {
                ["error_code"] = 1, ["details"] = "No device discovered", ["reason"] = "not-discovered"
            }),
            _ => null
        };

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.CommissionDeviceAsync("34970112332", CancellationToken.None));

        // Assert
        Assert.Equal("No device found. Is it in pairing mode, and on the same network or close to the Matter server's Bluetooth adapter?", exception.Message);
    }
}
