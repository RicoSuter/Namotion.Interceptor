using Namotion.Devices.Shelly.Scripts;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Scripts;

public class ShellyScriptSynchronizerTests
{
    private static readonly ShellyScriptDefinition Definition = new(
        "HomeBlaze test script",
        "test script",
        "// Test script for unit tests, version 2\nlet value = 1;\n" + new string('/', 3000) + "\n",
        "// Test script for unit tests");

    private static readonly ShellyScriptDefinition OtherDefinition = new(
        "HomeBlaze other test script",
        "other test script",
        "// Other test script\nlet other = 1;\n",
        "// Other test script");

    private const string HandInstalledCode = "// Test script for unit tests, version 1\nlet value = 0;\n";

    private static async Task<ShellyScriptSyncResult> InstallAsync(FakeShellyScriptDevice device)
    {
        using var client = device.CreateClient();
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);
        var scripts = await ShellyScriptSynchronizer.ListAsync(rpc, CancellationToken.None);
        return await ShellyScriptSynchronizer.InstallAsync(rpc, Definition, scripts, CancellationToken.None);
    }

    private static async Task RemoveAsync(FakeShellyScriptDevice device)
    {
        using var client = device.CreateClient();
        var rpc = FakeShellyScriptDevice.CreateRpcClient(client);
        var scripts = await ShellyScriptSynchronizer.ListAsync(rpc, CancellationToken.None);
        await ShellyScriptSynchronizer.RemoveAsync(rpc, Definition, scripts, CancellationToken.None);
    }

    private static void AssertInstalled(FakeShellyScriptDevice device, FakeScript script)
    {
        Assert.Equal(Definition.Name, script.Name);
        Assert.Equal(Definition.UploadedCode, script.Code);
        Assert.True(script.IsEnabled);
        Assert.True(script.IsRunning);
        Assert.Single(device.Scripts, other => other.Name == Definition.Name);
    }

    [Fact]
    public async Task WhenDeviceHasNoScript_ThenCreatesNamedScriptUploadsEnablesAndStarts()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();

        // Act
        var result = await InstallAsync(device);

        // Assert
        var script = Assert.Single(device.Scripts);
        AssertInstalled(device, script);
        Assert.Equal(new ShellyScriptSyncResult(ShellyScriptState.Running, script.Id, null), result);
        Assert.Equal(
            new[] { "Script.Create", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.Start", "Script.SetConfig" },
            device.WriteCalls);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptIsCurrentAndRunning_ThenWritesNothing()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.UploadedCode);

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Empty(device.WriteCalls);
        Assert.Equal(new ShellyScriptSyncResult(ShellyScriptState.Running, script.Id, null), result);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptIsCurrentButStoppedAndNotEnabled_ThenEnablesAndStartsWithoutUpload()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.UploadedCode, isEnabled: false, isRunning: false);

        // Act
        await InstallAsync(device);

        // Assert
        AssertInstalled(device, script);
        Assert.Equal(new[] { "Script.Start", "Script.SetConfig" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptCodeDiffers_ThenStopsUploadsAndStarts()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.ManagedHeader + "\n// older code\n");

        // Act
        var result = await InstallAsync(device);

        // Assert
        AssertInstalled(device, script);
        Assert.Equal(new ShellyScriptSyncResult(ShellyScriptState.Running, script.Id, null), result);
        Assert.Equal(new[] { "Script.Stop", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.Start" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenHandInstalledCopyRuns_ThenRenamesItBeforeUploadingAndKeepsOneScript()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var copy = device.Add("Phase netted energy counters", HandInstalledCode);

        // Act
        var result = await InstallAsync(device);

        // Assert
        AssertInstalled(device, copy);
        Assert.Single(device.Scripts);
        Assert.Equal(copy.Id, result.ScriptId);
        Assert.Equal(new[] { "Script.SetConfig", "Script.Stop", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.Start" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptWasRenamedOnDevice_ThenItIsTakenOver()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var renamed = device.Add("My renamed script", Definition.UploadedCode);

        // Act
        var result = await InstallAsync(device);

        // Assert
        AssertInstalled(device, renamed);
        Assert.Single(device.Scripts);
        Assert.Equal(new ShellyScriptSyncResult(ShellyScriptState.Running, renamed.Id, null), result);
        Assert.Equal(new[] { "Script.SetConfig" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenTwoCopiesExist_ThenFailsWithoutWriting()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, Definition.UploadedCode);
        device.Add("Phase netted energy counters", HandInstalledCode);

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, result.State);
        Assert.Null(result.ScriptId);
        Assert.Contains("more than one copy", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(device.WriteCalls);
    }

    [Fact]
    public async Task WhenForeignScriptHasHomeBlazeName_ThenFailsWithoutWriting()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, "// something else\n");

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, result.State);
        Assert.Contains(Definition.Name, result.Message);
        Assert.Empty(device.WriteCalls);
    }

    [Fact]
    public async Task WhenForeignScriptsExist_ThenTheyStayUnchanged()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var foreign = device.Add("Garage door", "// my own script\n");

        // Act
        await InstallAsync(device);

        // Assert
        Assert.Equal("Garage door", foreign.Name);
        Assert.Equal("// my own script\n", foreign.Code);
        Assert.True(foreign.IsRunning);
        Assert.Equal(2, device.Scripts.Count);
    }

    [Fact]
    public async Task WhenFirmwareHasNoScripts_ThenReturnsUnsupported()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { SupportsScripts = false };

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Unsupported, result.State);
        Assert.Equal(new[] { "Script.List" }, device.Calls);
    }

    [Fact]
    public async Task WhenScriptsAreListed_ThenNamesAndStatesAreRead()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add("Garage door", "// my own script\n", isEnabled: true, isRunning: false);
        using var client = device.CreateClient();

        // Act
        var scripts = await ShellyScriptSynchronizer.ListAsync(FakeShellyScriptDevice.CreateRpcClient(client), CancellationToken.None);

        // Assert
        var script = Assert.Single(scripts!);
        Assert.Equal(new ShellyDeviceScript(1, "Garage door", IsEnabled: true, IsRunning: false), script);
    }

    [Fact]
    public async Task WhenUploadIsInterrupted_ThenNextSyncUploadsAgainWithoutSecondScript()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, count) => method == "Script.PutCode" && count == 3 };
        await Assert.ThrowsAsync<ShellyRpcException>(() => InstallAsync(device));
        device.FailWhen = null;

        // Act
        await InstallAsync(device);

        // Assert
        AssertInstalled(device, Assert.Single(device.Scripts));
    }

    [Fact]
    public async Task WhenCreateIsInterruptedBeforeFirstChunk_ThenNextSyncCompletesTheSameScript()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, count) => method == "Script.PutCode" && count == 1 };
        await Assert.ThrowsAsync<ShellyRpcException>(() => InstallAsync(device));
        var createdId = Assert.Single(device.Scripts).Id;
        device.FailWhen = null;

        // Act
        await InstallAsync(device);

        // Assert
        var script = Assert.Single(device.Scripts);
        Assert.Equal(createdId, script.Id);
        AssertInstalled(device, script);
    }

    [Fact]
    public async Task WhenTakeoverIsInterrupted_ThenNextSyncCompletesTheSameScript()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, count) => method == "Script.PutCode" && count == 2 };
        var copy = device.Add("Phase netted energy counters", HandInstalledCode);
        await Assert.ThrowsAsync<ShellyRpcException>(() => InstallAsync(device));
        device.FailWhen = null;

        // Act
        await InstallAsync(device);

        // Assert
        AssertInstalled(device, copy);
        Assert.Single(device.Scripts);
    }

    [Fact]
    public async Task WhenStartFails_ThenThrowsWithDeviceMessage()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.Start" };

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => InstallAsync(device));
        Assert.Contains("Injected failure of Script.Start", exception.Message);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptIsCurrentAndEnabledButStopped_ThenOnlyStarts()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.UploadedCode, isRunning: false);

        // Act
        await InstallAsync(device);

        // Assert
        AssertInstalled(device, script);
        Assert.Equal(new[] { "Script.Start" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenHomeBlazeScriptIsCurrentAndRunningButNotEnabled_ThenOnlyEnables()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.UploadedCode, isEnabled: false);

        // Act
        await InstallAsync(device);

        // Assert
        AssertInstalled(device, script);
        Assert.Equal(new[] { "Script.SetConfig" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenForeignScriptHeadIsUndecodable_ThenItDoesNotBlockTheInstall()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var foreign = device.Add("Garage door", "// my own script\n");
        foreign.UndecodableFromOffset = 0;

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Running, result.State);
        Assert.Equal(2, device.Scripts.Count);
        Assert.Equal("// my own script\n", foreign.Code);
        AssertInstalled(device, device.Scripts.Single(script => script.Name == Definition.Name));
    }

    [Fact]
    public async Task WhenHomeBlazeScriptCodeReadIsUndecodable_ThenItIsUploadedAgain()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var script = device.Add(Definition.Name, Definition.UploadedCode);
        script.UndecodableFromOffset = 500;

        // Act
        var result = await InstallAsync(device);

        // Assert
        AssertInstalled(device, script);
        Assert.Equal(new ShellyScriptSyncResult(ShellyScriptState.Running, script.Id, null), result);
        Assert.Equal(new[] { "Script.Stop", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.PutCode", "Script.Start" }, device.WriteCalls);
    }

    [Theory]
    [InlineData("Script.List")]
    [InlineData("Script.GetCode")]
    [InlineData("Script.Create")]
    [InlineData("Script.SetConfig")]
    [InlineData("Script.Stop")]
    public async Task WhenRpcStepFails_ThenThrowsWithDeviceMessage(string failingMethod)
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, _) => method == failingMethod };
        if (failingMethod is "Script.GetCode" or "Script.Stop")
            device.Add(Definition.Name, Definition.ManagedHeader + "\n// older code\n");

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => InstallAsync(device));
        Assert.Contains($"Injected failure of {failingMethod}", exception.Message);
    }

    [Fact]
    public async Task WhenDeleteFailsWhileRemoving_ThenThrowsWithDeviceMessage()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { FailWhen = (method, _) => method == "Script.Delete" };
        device.Add(Definition.Name, Definition.UploadedCode, isRunning: false);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ShellyRpcException>(() => RemoveAsync(device));
        Assert.Contains("Injected failure of Script.Delete", exception.Message);
    }

    [Fact]
    public async Task WhenRemovingAndHomeBlazeScriptRuns_ThenStopsAndDeletesIt()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, Definition.UploadedCode);

        // Act
        await RemoveAsync(device);

        // Assert
        Assert.Empty(device.Scripts);
        Assert.Equal(new[] { "Script.Stop", "Script.Delete" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenRemovingAndHomeBlazeScriptIsStopped_ThenDeletesWithoutStop()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, Definition.UploadedCode, isRunning: false);

        // Act
        await RemoveAsync(device);

        // Assert
        Assert.Empty(device.Scripts);
        Assert.Equal(new[] { "Script.Delete" }, device.WriteCalls);
    }

    [Fact]
    public async Task WhenRemovingAndOnlyCopiesAndForeignScriptsExist_ThenChangesNothing()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add("Phase netted energy counters", HandInstalledCode);
        device.Add("My renamed script", Definition.UploadedCode);
        device.Add(Definition.Name, "// something else\n");

        // Act
        await RemoveAsync(device);

        // Assert
        Assert.Equal(3, device.Scripts.Count);
        Assert.Empty(device.WriteCalls);
    }

    [Fact]
    public async Task WhenAnotherDefinitionsScriptExists_ThenItIsNeitherTakenOverNorBlocking()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        var other = device.Add(OtherDefinition.Name, OtherDefinition.UploadedCode);

        // Act
        var installResult = await InstallAsync(device);
        var installed = device.Scripts.Single(script => script.Id != other.Id);
        await RemoveAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Running, installResult.State);
        Assert.Equal(installed.Id, installResult.ScriptId);
        Assert.Equal(Definition.Name, installed.Name);
        Assert.Equal(Definition.UploadedCode, installed.Code);

        var remaining = Assert.Single(device.Scripts);
        Assert.Same(other, remaining);
        Assert.Equal(OtherDefinition.Name, other.Name);
        Assert.Equal(OtherDefinition.UploadedCode, other.Code);
        Assert.True(other.IsEnabled);
        Assert.True(other.IsRunning);
    }

    [Fact]
    public async Task WhenScriptWithHomeBlazeNameHasAnotherDefinitionsHeader_ThenFailsWithoutWriting()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, OtherDefinition.UploadedCode);

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, result.State);
        Assert.Contains(Definition.Name, result.Message);
        Assert.Empty(device.WriteCalls);
    }

    [Fact]
    public async Task WhenFirstLineOnlyStartsWithManagedHeader_ThenItIsNotTakenAsHomeBlazes()
    {
        // Arrange
        var device = new FakeShellyScriptDevice();
        device.Add(Definition.Name, Definition.ManagedHeader + " Edited.\n// older code\n");

        // Act
        var result = await InstallAsync(device);

        // Assert
        Assert.Equal(ShellyScriptState.Failed, result.State);
        Assert.Contains(Definition.Name, result.Message);
        Assert.Empty(device.WriteCalls);
    }

    [Fact]
    public async Task WhenRemovingOnFirmwareWithoutScripts_ThenDoesNotThrow()
    {
        // Arrange
        var device = new FakeShellyScriptDevice { SupportsScripts = false };

        // Act
        await RemoveAsync(device);

        // Assert
        Assert.Equal(new[] { "Script.List" }, device.Calls);
    }
}
