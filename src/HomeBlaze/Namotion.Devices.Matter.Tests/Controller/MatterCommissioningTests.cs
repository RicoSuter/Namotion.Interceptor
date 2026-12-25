using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Commissioning;
using Namotion.Interceptor.Testing;
using Namotion.Matter;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Controller;

public class MatterCommissioningTests
{
    private const string FirstCode = "MT:Y.K90AFN00A90648G00";

    private const string SecondCode = "34970112332";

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

    [Theory]
    [InlineData("not-discovered", "The previous commissioning is still running.")]
    [InlineData(null, "The previous commissioning is still running.")]
    [InlineData("invalid-payload", "The pairing code is not valid.")]
    public async Task WhenCommissioningFailsWhileACanceledOneStillRuns_ThenItSaysThePreviousIsStillRunningUnlessTheCodeIsInvalid(string? reason, string expectedMessage)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync();
        StartCommissioningThatFailsForTheSecondCode(session, reason);
        using var cancellation = new CancellationTokenSource();
        var previous = session.Controller.CommissionAsync(FirstCode, networkOnly: true, cancellation.Token);
        await session.Server.ReadRequestAsync("commission_with_code");
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => previous);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.Controller.CommissionAsync(SecondCode, networkOnly: true, CancellationToken.None));

        // Assert
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Fact]
    public async Task WhenTheCanceledCommissioningEnded_ThenAFailureSaysItsOwnReason()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger);
        StartCommissioningThatFailsForTheSecondCode(session, "not-discovered");
        using var cancellation = new CancellationTokenSource();
        var previous = session.Controller.CommissionAsync(FirstCode, networkOnly: true, cancellation.Token);
        var previousRequest = await session.Server.ReadRequestAsync("commission_with_code");
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => previous);
        await session.Server.AnswerAsync(previousRequest, new MatterNodeBuilder(9).Build());
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message.Contains("node 9 succeeded", StringComparison.Ordinal)));

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.Controller.CommissionAsync(SecondCode, networkOnly: true, CancellationToken.None));

        // Assert
        Assert.Equal("No device found. Is it in pairing mode and on the same network?", exception.Message);
    }

    /// <summary>Leaves the commissioning of <see cref="FirstCode"/> open and fails the one of <see cref="SecondCode"/> with the reason.</summary>
    private static void StartCommissioningThatFailsForTheSecondCode(MatterTestSession session, string? reason)
    {
        session.Server.LeaveUnansweredRequestsOpen = true;
        session.Server.Handler = request =>
            request["command"]!.GetValue<string>() == "commission_with_code" && request["args"]!["code"]!.GetValue<string>() == SecondCode
                ? throw new FakeMatterServerErrorException(new JsonObject { ["error_code"] = 1, ["details"] = "Commissioning failed", ["reason"] = reason })
                : null;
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
