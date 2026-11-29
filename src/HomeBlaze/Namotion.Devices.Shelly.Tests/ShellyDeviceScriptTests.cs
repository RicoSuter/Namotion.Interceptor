using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public class ShellyDeviceScriptTests
{
    private const string EnergyDataStatus = """{ "emdata:0": { "id": 0, "total_act": 1000.0, "total_act_ret": 10.0 } }""";

    private static ShellyDevice CreateDevice(bool isEnabled = true, bool hasEnergyData = true)
    {
        var device = new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance)
        {
            HostAddress = "shelly.test",
            IsPhaseNettedEnergyScriptEnabled = isEnabled
        };
        device.UpdateScriptSubjects();
        if (hasEnergyData)
            device.ParseStatusComponents(Json(EnergyDataStatus));
        return device;
    }

    private static async Task SynchronizeAsync(ShellyDevice device, FakeShellyScriptDevice fake)
    {
        using var client = fake.CreateClient();
        await device.SynchronizeScriptsAsync(client, "shelly.test", CancellationToken.None);
    }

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
        device.UpdateScriptSubjects();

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
        Assert.Empty(fake.Calls);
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
    public async Task WhenStatusReportsScriptStoppedWithErrors_ThenScriptIsStoppedWithMessage()
    {
        // Arrange
        var device = CreateDevice();
        var fake = new FakeShellyScriptDevice();
        await SynchronizeAsync(device, fake);
        var id = device.PhaseNettedEnergyScript!.ScriptId;

        // Act
        device.ParseStatusComponents(Json($$"""{ "script:{{id}}": { "id": {{id}}, "running": false, "errors": ["crashed"] } }"""));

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
        device.ParseStatusComponents(Json("""{ "script:1": { "id": 1, "running": true } }"""));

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
        device.ParseStatusComponents(Json(EnergyDataStatus));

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
        device.ParseStatusComponents(Json(EnergyDataStatus), isPartialUpdate: true);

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
        device.ParseStatusComponents(Json($$"""{ "script:1": { "id": 1, "running": false }, "script:{{id}}": { "id": {{id}}, "running": true } }"""));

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
        Assert.True(device.IsScriptSynchronizationDue);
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
        Assert.False(device.IsScriptSynchronizationDue);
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
        Assert.False(device.IsScriptSynchronizationDue);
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
        Assert.True(device.IsScriptSynchronizationDue);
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
        Assert.True(device.IsScriptSynchronizationDue);
    }

    [Fact]
    public async Task WhenFullStatusLacksManagedScript_ThenSynchronizationIsNotDueUntilRetryInterval()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.FromHours(1);
        await SynchronizeAsync(device, new FakeShellyScriptDevice());

        // Act
        device.ParseStatusComponents(Json(EnergyDataStatus));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.False(device.IsScriptSynchronizationDue);
    }

    [Fact]
    public async Task WhenFullStatusLacksManagedScriptWithZeroRetryInterval_ThenSynchronizationIsDueAgain()
    {
        // Arrange
        var device = CreateDevice();
        device.RetryInterval = TimeSpan.Zero;
        await SynchronizeAsync(device, new FakeShellyScriptDevice());

        // Act
        device.ParseStatusComponents(Json(EnergyDataStatus));

        // Assert
        Assert.Equal(ShellyScriptState.Failed, device.PhaseNettedEnergyScript!.State);
        Assert.True(device.IsScriptSynchronizationDue);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
