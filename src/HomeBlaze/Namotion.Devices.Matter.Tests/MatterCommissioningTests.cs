using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.Matter;
using Namotion.Matter.Tests.Server;

namespace Namotion.Devices.Matter.Tests;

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
        Assert.Null(plan.Problem);
        Assert.Equal(capabilities, plan.Capabilities);
        Assert.Equal(expectedNetworkOnly, plan.NetworkOnly);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void WhenCodeNamesOnlyBluetooth_ThenBluetoothAndCredentialsAreRequired(bool bluetooth, bool wifi, bool thread, bool hasProblem)
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(MatterDiscoveryCapabilities.Bluetooth)], CreateServerInfo(bluetooth, wifi, thread));

        // Assert
        Assert.Equal(hasProblem, plan.Problem is not null);
        Assert.False(plan.NetworkOnly);
    }

    [Fact]
    public void WhenCodeIsManual_ThenCapabilitiesAreUnknown()
    {
        // Act
        var plan = MatterCommissioning.Plan([CreatePayload(null)], CreateServerInfo(bluetooth: false));

        // Assert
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
    public async Task WhenCommissioningSucceeds_ThenTheNodeIdIsReturned()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "commission_with_code"
            ? new MatterNodeBuilder(9).Build()
            : null;

        // Act
        var nodeId = await session.Controller.CommissionAsync("MT:Y.K90AFN00A90648G00", networkOnly: true, CancellationToken.None);

        // Assert
        Assert.Equal(9UL, nodeId);
        var request = await session.Server.ReadRequestAsync("commission_with_code");
        Assert.True(request["args"]!["network_only"]!.GetValue<bool>());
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

    [Fact]
    public async Task WhenConnectionClosesWhileCommissioning_ThenOperationSaysSoInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var commissioning = session.Controller.CommissionAsync("MT:Y.K90AFN00A90648G00", networkOnly: true, CancellationToken.None);
        await session.Server.ReadRequestAsync("commission_with_code");

        // Act
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => commissioning);
        Assert.Equal("The connection to the Matter server was closed. The device can still appear in the list.", exception.Message);
    }

    [Fact]
    public async Task WhenConnectionClosesWhileReadingTheCode_ThenOperationSaysSoInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var planning = session.Controller.PlanCommissioningAsync("34970112332", CancellationToken.None);
        await session.Server.ReadRequestAsync("parse_onboarding_payload");

        // Act
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => planning);
        Assert.Equal("The connection to the Matter server was closed.", exception.Message);
    }

    [Fact]
    public async Task WhenConnectionClosesWhileSettingCredentials_ThenOperationSaysSoInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        session.Server.LeaveUnansweredRequestsOpen = true;
        var saving = session.Controller.SetWifiCredentialsAsync("network", "password", CancellationToken.None);
        await session.Server.ReadRequestAsync("set_wifi_credentials");

        // Act
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => saving);
        Assert.Equal("The connection to the Matter server was closed.", exception.Message);
    }

    [Fact]
    public async Task WhenConnectionClosesWhileRemovingANode_ThenOperationSaysSoInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        session.Server.LeaveUnansweredRequestsOpen = true;
        var removing = session.Controller.Nodes[7].RemoveAsync(CancellationToken.None);
        await session.Server.ReadRequestAsync("remove_node");

        // Act
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => removing);
        Assert.Equal("The connection to the Matter server was closed.", exception.Message);
    }

    [Fact]
    public async Task WhenCodeIsNotValid_ThenTheFailureIsLoggedAsInformationWithoutStackTrace()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger);
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "parse_onboarding_payload"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 8, ["details"] = "Invalid pairing code checksum" })
            : null;

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.PlanCommissioningAsync("12345678901", CancellationToken.None));

        // Assert
        var entry = Assert.Single(logger.Entries, entry => entry.Message.StartsWith("Commissioning", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains("The pairing code is not valid.", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenCommissioningFailsUnexpectedly_ThenAWarningWithStackTraceIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger);
        session.Server.Handler = request => request["command"]!.GetValue<string>() == "commission_with_code"
            ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 7, ["details"] = "Stack failure" })
            : null;

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Controller.CommissionAsync("34970112332", networkOnly: true, CancellationToken.None));

        // Assert
        var entry = Assert.Single(logger.Entries, entry => entry.Message.StartsWith("Commissioning", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.IsType<MatterException>(entry.Exception);
    }

    [Theory]
    [InlineData(MatterErrorCode.InvalidArguments, null, "The pairing code is not valid.", true)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.InvalidPayload, "The pairing code is not valid.", true)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.NotDiscovered, "No device found. Is it in pairing mode and on the same network?", true)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.PasscodeMismatch, "The device rejected the pairing code.", true)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.AttestationRejected, "The device's certificates were not accepted.", false)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.Timeout, "The device did not respond in time.", false)]
    [InlineData(MatterErrorCode.NodeCommissionFailed, MatterCommissioningFailureReason.Other, "The device could not be added.", false)]
    [InlineData(MatterErrorCode.SdkStackError, null, "The device could not be added.", false)]
    public void WhenCommissioningFails_ThenTheReasonIsExplainedInPlainWordsAndOnlyCodeAndDeviceStateAreUserErrors(
        MatterErrorCode errorCode, MatterCommissioningFailureReason? reason, string expectedMessage, bool expectedIsUserError)
    {
        // Arrange
        var exception = new MatterException(errorCode, "technical details", commissioningFailureReason: reason);

        // Act
        var message = MatterCommissioning.GetFailureMessage(exception, out var isUserError);

        // Assert
        Assert.Equal(expectedMessage, message);
        Assert.Equal(expectedIsUserError, isUserError);
    }
}
