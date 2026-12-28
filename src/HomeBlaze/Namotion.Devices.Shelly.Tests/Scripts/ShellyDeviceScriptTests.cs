using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Authentication;
using Namotion.Devices.Shelly.Scripts;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Scripts;

public class ShellyDeviceScriptTests
{
    private const string EnergyDataStatus = """{ "emdata:0": { "id": 0, "total_act": 1000.0, "total_act_ret": 10.0 }, "sys": { "uptime": 100 } }""";
    private const string BluetoothStatus = """{ "ble": {} }""";

    private static ShellyDevice CreateDevice(
        bool isEnabled = true,
        bool hasEnergyData = true,
        ILogger<ShellyDevice>? logger = null,
        bool isRelayEnabled = false,
        bool hasBluetooth = false)
    {
        var device = new ShellyDevice(new TestHttpClientFactory(), logger ?? NullLogger<ShellyDevice>.Instance)
        {
            HostAddress = "shelly.test",
            IsPhaseNettedEnergyScriptEnabled = isEnabled,
            IsBluetoothRelayEnabled = isRelayEnabled
        };
        device.ManagedScripts.UpdateSubjects();
        if (hasEnergyData)
            device.StatusMapper.Apply(Json(EnergyDataStatus));
        if (hasBluetooth)
            device.StatusMapper.Apply(Json(BluetoothStatus));
        return device;
    }

    private static async Task SynchronizeAsync(ShellyDevice device, FakeShellyScriptDevice fake, string? firmwareVersion = "1.7.0")
    {
        using var client = fake.CreateClient();
        var authentication = new ShellyAuthentication("shelly.test", null, TimeProvider.System, client)
        {
            FirmwareVersion = firmwareVersion is null ? null : Version.Parse(firmwareVersion)
        };
        await device.ManagedScripts.SynchronizeAsync(client, authentication, CancellationToken.None);
    }

    private static async Task SynchronizeAsync(ShellyDevice device, ShellyAuthentication authentication)
    {
        using var client = new HttpClient();
        await device.ManagedScripts.SynchronizeAsync(client, authentication, CancellationToken.None);
    }

    private static FakeShellyServer CreateServer(FakeShellyScriptDevice fake, string? password) =>
        new() { Password = password, RpcHandler = fake.Handle };

    // The device only synchronizes with an authentication that matches its host address and password.
    private static ShellyAuthentication CreateAuthentication(ShellyDevice device, FakeShellyServer server, string? password, TimeProvider? timeProvider = null)
    {
        device.HostAddress = server.HostAddress;
        device.Password = password;
        return new ShellyAuthentication(server.HostAddress, password, timeProvider ?? TimeProvider.System);
    }

    private static int ReadCount(FakeShellyRequest request) =>
        int.Parse(Regex.Match(request.Authorization!, "nc=([0-9a-f]{8})").Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    [Fact]
    public void WhenSettingIsOn_ThenScriptSubjectIsPending()
    {
        // Arrange & Act
        var device = CreateDevice();

        // Assert
        Assert.NotNull(device.PhaseNettedEnergyScript);
        Assert.Equal(ShellyScriptState.Pending, device.PhaseNettedEnergyScript.State);
    }

    [Fact]
    public void WhenSettingTurnsOff_ThenScriptSubjectIsRemoved()
    {
        // Arrange
        var device = CreateDevice();
        device.IsPhaseNettedEnergyScriptEnabled = false;

        // Act
        device.ManagedScripts.UpdateSubjects();

        // Assert
        Assert.Null(device.PhaseNettedEnergyScript);
    }

    [Fact]
    public async Task WhenSyncSucceeds_ThenScriptIsRunningWithDeviceId()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        var script = Assert.Single(fake.Scripts);
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(script.Id, device.PhaseNettedEnergyScript.ScriptId);
        Assert.Equal(ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode, script.Code);
    }

    [Fact]
    public async Task WhenDeviceHasNoEnergyData_ThenScriptIsUnsupportedAndNothingIsWritten()
    {
        // Arrange
        var device = CreateDevice(hasEnergyData: false);
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Unsupported, device.PhaseNettedEnergyScript!.State);
        Assert.Empty(fake.WriteCalls);
    }

    [Fact]
    public async Task WhenDeviceHasPassword_ThenScriptIsInstalledWithDigestAuthentication()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "secret");
        var authentication = CreateAuthentication(device, server, "secret");

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        var script = Assert.Single(fake.Scripts);
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(script.Id, device.PhaseNettedEnergyScript.ScriptId);
        Assert.Equal(ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode, script.Code);

        // The fake device checks the digest over POST and /rpc; only the first request goes without one, to get the challenge.
        Assert.All(server.Requests, request => Assert.True(request.IsRpc));
        Assert.Equal(0, server.FailedAuthentications);
        Assert.Equal(1, server.IssuedNonceCount);
        var authorizedRequests = server.Requests.Skip(1).ToList();
        Assert.Null(server.Requests[0].Authorization);
        Assert.Equal(fake.Calls.Count, authorizedRequests.Count);
        Assert.Equal(Enumerable.Range(1, authorizedRequests.Count), authorizedRequests.Select(ReadCount));
    }

    [Fact]
    public async Task WhenDeviceHasPasswordAndSettingIsOff_ThenHomeBlazeScriptIsDeletedWithDigestAuthentication()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false);
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);
        await using var server = CreateServer(fake, "secret");
        var authentication = CreateAuthentication(device, server, "secret");

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Empty(fake.Scripts);
        Assert.Equal(["Script.List", "Script.GetCode", "Script.Stop", "Script.Delete"], fake.Calls);
        Assert.Equal(0, server.FailedAuthentications);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenPasswordIsRejected_ThenScriptIsFailedAndNoScriptRequestFollowsBeforeRetryInterval()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "correct");
        var authentication = CreateAuthentication(device, server, "wrong", new FakeTimeProvider());

        // Act
        await SynchronizeAsync(device, authentication);
        var requestCount = server.Requests.Count;
        var isDue = device.ManagedScripts.IsSynchronizationDue;
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyAuthenticationException.PasswordRejectedMessage, device.PhaseNettedEnergyScript.StatusMessage);
        Assert.Equal(2, requestCount);
        Assert.False(isDue);
        Assert.Equal(requestCount, server.Requests.Count);
        Assert.Equal(1, server.FailedAuthentications);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task WhenDeviceRequiresPasswordAndNoneIsSet_ThenScriptIsFailedWithPasswordRequiredMessage()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "secret");
        var authentication = CreateAuthentication(device, server, null);

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyAuthenticationException.PasswordRequiredMessage, device.PhaseNettedEnergyScript.StatusMessage);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
        Assert.Null(Assert.Single(server.Requests).Authorization);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task WhenDeviceHasNoPassword_ThenScriptIsInstalledWithoutAuthentication()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, null);
        var authentication = CreateAuthentication(device, server, null);

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode, Assert.Single(fake.Scripts).Code);
        Assert.Equal(fake.Calls.Count, server.Requests.Count);
        Assert.All(server.Requests, request => Assert.Null(request.Authorization));
    }

    [Fact]
    public async Task WhenSyncThrows_ThenScriptIsFailedWithMessage()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.Start" };

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Contains("Injected failure of Script.Start", device.PhaseNettedEnergyScript.StatusMessage);
        Assert.Null(device.PhaseNettedEnergyScript.ScriptId);
    }

    [Fact]
    public async Task WhenSettingIsOff_ThenSyncDeletesHomeBlazeScript()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false);
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Empty(fake.Scripts);
        Assert.Null(device.PhaseNettedEnergyScript);
    }

    [Fact]
    public async Task WhenSettingTurnsOffWithoutUpdatingSubjects_ThenSyncInstallsUntilSubjectsAreUpdated()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        device.IsPhaseNettedEnergyScriptEnabled = false;

        // Act
        await SynchronizeAsync(device, fake);
        var scriptsBeforeUpdate = fake.Scripts.Count;
        device.ManagedScripts.UpdateSubjects();
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(1, scriptsBeforeUpdate);
        Assert.Empty(fake.Scripts);
        Assert.Null(device.PhaseNettedEnergyScript);
    }

    [Fact]
    public async Task WhenSettingTurnsOnWithoutUpdatingSubjects_ThenSyncDoesNotInstall()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false);
        var fake = new FakeShellyScriptDevice();
        device.IsPhaseNettedEnergyScriptEnabled = true;

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Empty(fake.Scripts);
        Assert.Null(device.PhaseNettedEnergyScript);
    }

    [Fact]
    public async Task WhenScriptIsSynchronized_ThenTheNextSyncLeavesIt()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);
        var script = Assert.Single(fake.Scripts);
        script.IsRunning = false;

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.False(script.IsRunning);
        Assert.Single(fake.Calls, call => call == "Script.List");
    }

    [Fact]
    public async Task WhenSettingChangesAfterSync_ThenSynchronizationIsDueAgain()
    {
        // Arrange
        var device = CreateDevice();
        await SynchronizeAsync(device, new FakeShellyScriptDevice());
        device.IsPhaseNettedEnergyScriptEnabled = false;

        // Act
        device.ManagedScripts.UpdateSubjects();

        // Assert
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenRemoveFails_ThenFailureIsLoggedAsDebugAndRetried()
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(isEnabled: false, logger: logger);
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.Delete" };
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode, isRunning: false);

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(new[] { LogLevel.Debug }, logger.Levels);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenInstallFailsAfterRemoveFailed_ThenFirstInstallFailureIsLoggedAsWarning()
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(isEnabled: false, logger: logger);
        device.RetryInterval = TimeSpan.Zero;
        var fake = new FakeShellyScriptDevice { FailWhen = (method, _) => method is "Script.Delete" or "Script.Start" };
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode, isRunning: false);
        await SynchronizeAsync(device, fake);
        device.IsPhaseNettedEnergyScriptEnabled = true;
        device.ManagedScripts.UpdateSubjects();

        // Act
        await SynchronizeAsync(device, fake);
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(new[] { LogLevel.Debug, LogLevel.Warning, LogLevel.Debug }, logger.Levels);
    }

    [Theory]
    [InlineData(ShellyScriptState.Pending, null)]
    [InlineData(ShellyScriptState.Running, "Success")]
    [InlineData(ShellyScriptState.Stopped, "Warning")]
    [InlineData(ShellyScriptState.Failed, "Error")]
    [InlineData(ShellyScriptState.Unsupported, "Warning")]
    public void WhenScriptHasState_ThenIconColorMatches(ShellyScriptState state, string? expectedColor)
    {
        // Arrange
        var script = new ShellyScript("Test script");

        // Act
        script.State = state;

        // Assert
        Assert.Equal(expectedColor, script.IconColor);
    }

    [Fact]
    public async Task WhenStatusReportsScriptStoppedWithErrors_ThenScriptIsStoppedWithMessage()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);
        var id = device.PhaseNettedEnergyScript!.ScriptId;

        // Act
        device.StatusMapper.Apply(Json($$"""{ "script:{{id}}": { "id": {{id}}, "running": false, "errors": ["crashed"] } }"""));

        // Assert
        Assert.Equal(ShellyScriptState.Stopped, device.PhaseNettedEnergyScript.State);
        Assert.Equal("crashed", device.PhaseNettedEnergyScript.StatusMessage);
    }

    [Fact]
    public async Task WhenStatusArrivesAfterFailedSync_ThenFailedStateIsKept()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);
        fake.Add("Phase netted energy counters", "// Phase netted energy counters for the Shelly Pro 3EM, version 1.0.0.\n");
        await SynchronizeAsync(device, fake);

        // Act
        device.StatusMapper.Apply(Json("""{ "script:1": { "id": 1, "running": true } }"""));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
    }

    [Fact]
    public async Task WhenFullStatusLacksManagedScript_ThenScriptIsFailedAsMissing()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);

        // Act
        device.StatusMapper.Apply(Json(EnergyDataStatus));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Null(device.PhaseNettedEnergyScript.ScriptId);
    }

    [Fact]
    public async Task WhenPartialStatusLacksManagedScript_ThenScriptStaysRunning()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);

        // Act
        device.StatusMapper.Apply(Json(EnergyDataStatus), isPartialUpdate: true);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
    }

    [Fact]
    public async Task WhenStatusIsForAnotherScript_ThenItIsIgnored()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        fake.Add("Garage door", "// my own script\n");
        await SynchronizeAsync(device, fake);
        var id = device.PhaseNettedEnergyScript!.ScriptId;

        // Act
        device.StatusMapper.Apply(Json($$"""{ "script:1": { "id": 1, "running": false }, "script:{{id}}": { "id": {{id}}, "running": true } }"""));

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript.State);
    }

    [Fact]
    public async Task WhenDeviceStateIsReset_ThenScriptIsPendingAndSupportIsCleared()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);

        // Act
        device.ResetForConfigurationChange();

        // Assert
        Assert.Equal(ShellyScriptState.Pending, device.PhaseNettedEnergyScript!.State);
        Assert.Null(device.PhaseNettedEnergyScript.ScriptId);

        await SynchronizeAsync(device, new FakeShellyScriptDevice());
        Assert.Equal(ShellyScriptState.Unsupported, device.PhaseNettedEnergyScript.State);
        Assert.Null(device.PhaseNettedEnergyScript.ScriptId);
    }

    [Fact]
    public void WhenDeviceIsCreated_ThenSynchronizationIsDue()
    {
        // Arrange & Act
        var device = CreateDevice();

        // Assert
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenSyncSucceeds_ThenSynchronizationIsNotDue()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenSyncResultIsFailed_ThenSynchronizationIsNotDueUntilRetryInterval()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);
        fake.Add("Phase netted energy counters", "// Phase netted energy counters for the Shelly Pro 3EM, version 1.0.0.\n");

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenSyncResultIsFailedWithZeroRetryInterval_ThenSynchronizationIsDueAgain()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.Zero;
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);
        fake.Add("Phase netted energy counters", "// Phase netted energy counters for the Shelly Pro 3EM, version 1.0.0.\n");

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenSyncFailsWithZeroRetryInterval_ThenSynchronizationIsDueAgain()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.Zero;
        var fake = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.Start" };

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenFullStatusLacksManagedScript_ThenSynchronizationIsNotDueUntilRetryInterval()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.FromHours(1);
        await SynchronizeAsync(device, new FakeShellyScriptDevice());

        // Act
        device.StatusMapper.Apply(Json(EnergyDataStatus));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenFullStatusLacksManagedScriptWithZeroRetryInterval_ThenSynchronizationIsDueAgain()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.Zero;
        await SynchronizeAsync(device, new FakeShellyScriptDevice());

        // Act
        device.StatusMapper.Apply(Json(EnergyDataStatus));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenRelayIsOnAndSupported_ThenRelayScriptIsInstalledAndRunning()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false, isRelayEnabled: true, hasBluetooth: true);
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        var script = Assert.Single(fake.Scripts);
        Assert.Equal(ShellyScriptDefinition.BluetoothRelay.Name, script.Name);
        Assert.Equal(ShellyScriptDefinition.BluetoothRelay.UploadedCode, script.Code);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
        Assert.Equal(script.Id, device.BluetoothRelayScript.ScriptId);
    }

    [Fact]
    public void WhenRelaySettingIsOff_ThenRelayScriptSubjectIsNull()
    {
        // Arrange & Act
        var device = CreateDevice();

        // Assert
        Assert.Null(device.BluetoothRelayScript);
    }

    [Theory]
    [InlineData(false, "1.7.0", "The device has no Bluetooth")]
    [InlineData(true, null, "The firmware version is unknown")]
    [InlineData(true, "1.4.4", "Requires firmware 1.5.0 or newer")]
    [InlineData(true, "1.5.0", null)]
    [InlineData(true, "2.0.1", null)]
    public void WhenRelaySupportIsChecked_ThenBluetoothAndFirmwareVersionDecide(bool hasBluetooth, string? firmwareVersion, string? expectedMessage)
    {
        // Act
        var message = ShellyManagedScripts.GetBluetoothRelayUnsupportedMessage(
            hasBluetooth, firmwareVersion is null ? null : Version.Parse(firmwareVersion));

        // Assert
        Assert.Equal(expectedMessage, message);
    }

    [Fact]
    public async Task WhenDeviceHasNoBluetooth_ThenRelayScriptIsUnsupportedAndNothingIsWritten()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false, isRelayEnabled: true, hasBluetooth: false);
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Unsupported, device.BluetoothRelayScript!.State);
        Assert.Equal("The device has no Bluetooth", device.BluetoothRelayScript.StatusMessage);
        Assert.Empty(fake.WriteCalls);
    }

    [Fact]
    public async Task WhenFirmwareIsOlderThan150_ThenRelayScriptIsUnsupported()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false, isRelayEnabled: true, hasBluetooth: true);
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake, firmwareVersion: "1.3.3");

        // Assert
        Assert.Equal(ShellyScriptState.Unsupported, device.BluetoothRelayScript!.State);
        Assert.Equal("Requires firmware 1.5.0 or newer", device.BluetoothRelayScript.StatusMessage);
        Assert.Empty(fake.WriteCalls);
    }

    [Fact]
    public async Task WhenBothScriptsAreSynchronized_ThenScriptsAreListedOnce()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        var fake = new FakeShellyScriptDevice();

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Single(fake.Calls, call => call == "Script.List");
        Assert.Equal(2, fake.Scripts.Count);
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
    }

    [Fact]
    public async Task WhenRelaySyncFails_ThenTheNextSyncRetriesOnlyTheRelay()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        device.RetryInterval = TimeSpan.Zero;
        var fake = new FakeShellyScriptDevice { FailWhen = (method, count) => method == "Script.Create" && count == 2 };
        await SynchronizeAsync(device, fake);
        Assert.Equal(ShellyScriptState.Failed, device.BluetoothRelayScript!.State);
        var phaseNettedEnergyScript = Assert.Single(fake.Scripts);
        phaseNettedEnergyScript.IsRunning = false;
        fake.FailWhen = null;

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.False(phaseNettedEnergyScript.IsRunning);
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript.State);
        Assert.Single(fake.Scripts, script => script.Name == ShellyScriptDefinition.BluetoothRelay.Name && script.IsRunning);
    }

    [Fact]
    public async Task WhenOneScriptIsRemovedAndAnotherInstalled_ThenBothSucceedInOneSync()
    {
        // Arrange
        var device = CreateDevice(isEnabled: false, isRelayEnabled: true, hasBluetooth: true);
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        var script = Assert.Single(fake.Scripts);
        Assert.Equal(ShellyScriptDefinition.BluetoothRelay.Name, script.Name);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenStatusReportsRelayScriptStopped_ThenOnlyRelayScriptIsStopped()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        await SynchronizeAsync(device, new FakeShellyScriptDevice());
        var phaseNettedEnergyId = device.PhaseNettedEnergyScript!.ScriptId;
        var relayId = device.BluetoothRelayScript!.ScriptId;

        // Act
        device.StatusMapper.Apply(Json($$"""
            {
                "script:{{phaseNettedEnergyId}}": { "id": {{phaseNettedEnergyId}}, "running": true },
                "script:{{relayId}}": { "id": {{relayId}}, "running": false }
            }
            """), isPartialUpdate: true);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript.State);
        Assert.Equal(ShellyScriptState.Stopped, device.BluetoothRelayScript.State);
    }

    [Fact]
    public async Task WhenFullStatusLacksRelayScript_ThenOnlyRelayScriptIsMissing()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        device.RetryInterval = TimeSpan.Zero;
        await SynchronizeAsync(device, new FakeShellyScriptDevice());
        var phaseNettedEnergyId = device.PhaseNettedEnergyScript!.ScriptId;

        // Act
        device.StatusMapper.Apply(Json($$"""{ "script:{{phaseNettedEnergyId}}": { "id": {{phaseNettedEnergyId}}, "running": true }, "sys": { "uptime": 100 } }"""));

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript.State);
        Assert.Equal(ShellyScriptState.Failed, device.BluetoothRelayScript!.State);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenInstallFailsWithTransportFailure_ThenRemainingScriptsSendNoRequestAndWaitForRetry(bool isTimeout)
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true, logger: logger);
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice
        {
            ThrowWhen = (method, _) => method != "Script.Create" ? null :
                isTimeout ? new TaskCanceledException("Timed out") : new HttpRequestException("Connection refused")
        };

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(new[] { "Script.List", "Script.Create" }, fake.Calls);
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Failed, device.BluetoothRelayScript!.State);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
        Assert.Equal(new[] { LogLevel.Warning, LogLevel.Warning }, logger.Levels);
    }

    [Fact]
    public async Task WhenInstallFailsWithTransportFailureAndZeroRetryInterval_ThenNextSyncInstallsBoth()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        device.RetryInterval = TimeSpan.Zero;
        var fake = new FakeShellyScriptDevice
        {
            ThrowWhen = (method, _) => method == "Script.Create" ? new HttpRequestException("Connection refused") : null
        };
        await SynchronizeAsync(device, fake);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
        fake.ThrowWhen = null;

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
        Assert.Equal(2, fake.Scripts.Count);
    }

    [Fact]
    public async Task WhenRemovalFailsWithTransportFailure_ThenRemainingRemovalSendsNoRequest()
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(isEnabled: false, logger: logger);
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice
        {
            ThrowWhen = (method, _) => method == "Script.GetCode" ? new HttpRequestException("Connection refused") : null
        };
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode);
        fake.Add(ShellyScriptDefinition.BluetoothRelay.Name, ShellyScriptDefinition.BluetoothRelay.UploadedCode);

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(new[] { "Script.List", "Script.GetCode" }, fake.Calls);
        Assert.Equal(2, fake.Scripts.Count);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
        Assert.Equal(new[] { LogLevel.Debug, LogLevel.Debug }, logger.Levels);
    }

    [Fact]
    public async Task WhenInstallFailsWithRpcError_ThenTheOtherScriptIsStillInstalled()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice { FailWhen = (method, count) => method == "Script.Create" && count == 1 };

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
        Assert.Single(fake.Scripts, script => script.Name == ShellyScriptDefinition.BluetoothRelay.Name && script.IsRunning);
    }

    [Fact]
    public async Task WhenScriptListFails_ThenBothScriptsWaitForRetryAndOnlyTheInstallLogsAWarning()
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(logger: logger);
        device.RetryInterval = TimeSpan.FromHours(1);
        var fake = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.List" };

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Equal(new[] { "Script.List" }, fake.Calls);
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
        Assert.Equal(new[] { LogLevel.Warning, LogLevel.Debug }, logger.Levels);
    }

    [Fact]
    public async Task WhenDeviceHasPassword_ThenBothScriptsAreInstalledWithDigestAuthentication()
    {
        // Arrange
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true);
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "secret");
        var authentication = CreateAuthentication(device, server, "secret");
        authentication.FirmwareVersion = new Version(1, 7, 0);

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Running, device.BluetoothRelayScript!.State);
        Assert.Single(fake.Scripts, script => script.Name == ShellyScriptDefinition.BluetoothRelay.Name &&
            script.Code == ShellyScriptDefinition.BluetoothRelay.UploadedCode && script.IsRunning);
        Assert.Single(fake.Calls, call => call == "Script.List");
        Assert.Equal(0, server.FailedAuthentications);
        Assert.Equal(1, server.IssuedNonceCount);
        var authorizedRequests = server.Requests.Skip(1).ToList();
        Assert.Equal(fake.Calls.Count, authorizedRequests.Count);
        Assert.Equal(Enumerable.Range(1, authorizedRequests.Count), authorizedRequests.Select(ReadCount));
    }

    [Fact]
    public async Task WhenPasswordIsRejected_ThenBothScriptsFailWithoutFurtherRequests()
    {
        // Arrange
        var logger = new RecordingLogger();
        var device = CreateDevice(isRelayEnabled: true, hasBluetooth: true, logger: logger);
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "correct");
        var authentication = CreateAuthentication(device, server, "wrong", new FakeTimeProvider());
        authentication.FirmwareVersion = new Version(1, 7, 0);

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(ShellyScriptState.Failed, device.BluetoothRelayScript!.State);
        Assert.Equal(ShellyAuthenticationException.PasswordRejectedMessage, device.BluetoothRelayScript.StatusMessage);
        Assert.False(device.ManagedScripts.IsSynchronizationDue);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(1, server.FailedAuthentications);
        Assert.Empty(fake.Calls);
        Assert.Equal(new[] { LogLevel.Warning, LogLevel.Warning }, logger.Levels);
    }

    [Fact]
    public async Task WhenDeviceHasNoPassword_ThenOnlyScriptReadsGoThroughTheOpenClient()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        fake.Add(ShellyScriptDefinition.PhaseNettedEnergy.Name, ShellyScriptDefinition.PhaseNettedEnergy.UploadedCode + "// outdated\n");
        using var openHandler = new RecordingHandler(fake);
        using var commandHandler = new RecordingHandler(fake);
        using var openClient = new HttpClient(openHandler, disposeHandler: false);
        using var commandClient = new HttpClient(commandHandler, disposeHandler: false);
        var authentication = new ShellyAuthentication("shelly.test", null, TimeProvider.System, commandClient);

        // Act
        await device.ManagedScripts.SynchronizeAsync(openClient, authentication, CancellationToken.None);

        // Assert
        Assert.Equal(ShellyScriptState.Running, device.PhaseNettedEnergyScript!.State);
        Assert.Equal(["Script.GetCode", "Script.List"], openHandler.Methods.Distinct().Order());
        Assert.Contains("Script.PutCode", commandHandler.Methods);
        Assert.Equal(fake.WriteCalls, commandHandler.Methods);
        Assert.Equal(fake.Calls.Count, openHandler.Methods.Count + commandHandler.Methods.Count);
    }

    [Fact]
    public async Task WhenPasswordChangedSinceTheConnectionStarted_ThenSyncSendsNothingAndStaysDue()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        device.Password = "changed";

        // Act
        await SynchronizeAsync(device, fake);

        // Assert
        Assert.Empty(fake.Calls);
        Assert.Equal(ShellyScriptState.Pending, device.PhaseNettedEnergyScript!.State);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    [Fact]
    public async Task WhenPasswordChangedOnAPasswordDevice_ThenNoRequestUsesTheOldPassword()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await using var server = CreateServer(fake, "secret");
        var authentication = CreateAuthentication(device, server, "secret");
        device.Password = "new secret";

        // Act
        await SynchronizeAsync(device, authentication);

        // Assert
        Assert.Empty(server.Requests);
        Assert.True(device.ManagedScripts.IsSynchronizationDue);
    }

    private sealed class RecordingHandler(FakeShellyScriptDevice fake) : DelegatingHandler(fake)
    {
        public List<string> Methods { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Methods.Add(body.RootElement.GetProperty("method").GetString()!);
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class RecordingLogger : ILogger<ShellyDevice>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
        }
    }
}
