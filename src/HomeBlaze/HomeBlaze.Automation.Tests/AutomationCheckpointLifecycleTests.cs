using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Automation.Tests.Testing;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

public class AutomationCheckpointLifecycleTests
{
    private static Action<Automation> Washer() => automation =>
    {
        automation.States = ["Idle", "Running"];
        automation.InitialState = "Idle";
        automation.Rules = Keyed(("started", Create("Started", AutomationRuleMode.On, [When("/Weather/Power > 500")], [Enter("Running")], inState: "Idle")));
    };

    // Closes the blinds on a gust and stalls in a run on rain, which ignores the cancellation of a stop until it ends.
    private static Action<Automation> Closer() => automation => automation.Rules = Keyed(
        ("close", On("Close", When("/Weather/Gust > 8"), Invoke("/Blinds/Close"))),
        ("stall", On("Stall", When("/Weather/Rain > 0"), Invoke("/Blinds/Stall"))));

    private static async Task<string?> ReadStateAsync(string path)
    {
        using var checkpoint = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        return checkpoint.RootElement.GetProperty("currentState").GetString();
    }

    private static async Task<long?> ReadRunCountAsync(string path, string ruleKey)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var checkpoint = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var rules = checkpoint.RootElement.GetProperty("rules");
        return rules.TryGetProperty(ruleKey, out var rule) && rule.TryGetProperty("runCount", out var runCount) ? runCount.GetInt64() : null;
    }

    [Fact]
    public async Task WhenTheCheckpointCannotBeRead_ThenItIsMovedAsideAndTheErrorStaysUntilAReset()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation =>
        {
            Washer()(automation);
            automation.Rules["close"] = On("Close", When("/Weather/Gust > 8"), Invoke("/Blinds/Close"));
        });
        await host.StopAsync();
        await File.WriteAllTextAsync(host.CheckpointPath, "{ \"currentState\": ");

        // Act
        await ((IHostedService)host.Automation).StartAsync(CancellationToken.None);
        await host.FlushAsync();
        var stateAfterTheStart = host.Automation.CurrentState;
        var messageAfterTheStart = host.Automation.StatusMessage;
        host.Weather.Gust = 9;
        await host.FlushAsync();
        var statusAfterARun = host.Automation.Status;
        var runs = host.Blinds.CloseCount;
        await host.ResetAsync();

        // Assert
        var setAside = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(host.CheckpointPath)!, "checkpoint.json.unreadable-*"));
        Assert.Equal("{ \"currentState\": ", await File.ReadAllTextAsync(setAside));
        Assert.Equal("Idle", stateAfterTheStart);
        Assert.StartsWith("The checkpoint could not be read and was moved to " + setAside, messageAfterTheStart);
        Assert.Equal(1, runs);
        Assert.Equal(ServiceStatus.Error, statusAfterARun);
        Assert.Equal(ServiceStatus.Running, host.Automation.Status);
        Assert.Null(host.Automation.StatusMessage);
    }

    [Fact]
    public async Task WhenTheCheckpointCannotBeReadAndAValidConfigurationIsSaved_ThenTheErrorIsCleared()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(Washer());
        await host.StopAsync();
        await File.WriteAllTextAsync(host.CheckpointPath, "not a checkpoint");
        await ((IHostedService)host.Automation).StartAsync(CancellationToken.None);
        await host.FlushAsync();
        var statusAfterTheStart = host.Automation.Status;

        // Act
        await host.SaveAsync();

        // Assert
        Assert.Equal(ServiceStatus.Error, statusAfterTheStart);
        Assert.Equal(ServiceStatus.Running, host.Automation.Status);
    }

    [Fact]
    public async Task WhenTheAutomationMoves_ThenItKeepsItsCheckpoint()
    {
        // Arrange
        await using var host = await HostedAutomationTestHost.StartAsync();
        var automation = await host.AddAutomationAsync("Storm", Washer());
        host.Weather.Power = 600;
        await automation.FlushAsync();
        host.Weather.Power = 0;
        await automation.FlushAsync();
        var id = automation.DataDirectoryId;
        var basement = new TestRoot();
        host.Graph.Add("Basement", basement);

        // Act
        // As storage moves a file: the same instance is added to its new folder before it is removed from the old one.
        basement.Children = new Dictionary<string, IInterceptorSubject> { ["Storm"] = automation };
        host.Graph.Remove("Storm");
        await automation.FlushAsync();
        var stateAfterTheMove = automation.CurrentState;
        var runsAfterTheMove = automation.Rules["started"].RunCount;

        // Removed and added at another path, it stops and starts again from its checkpoint.
        basement.Children = new Dictionary<string, IInterceptorSubject>();
        await automation.WaitForHostedServicesStoppedAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        host.Graph.Add("Laundry", automation);
        await HostedAutomationTestHost.WaitUntilRunningAsync(automation);

        // Assert
        Assert.Equal("Running", stateAfterTheMove);
        Assert.Equal(1L, runsAfterTheMove);
        Assert.Equal("Running", automation.CurrentState);
        Assert.Equal(1L, automation.Rules["started"].RunCount);
        Assert.Equal(id, automation.DataDirectoryId);
        Assert.Same(automation, Assert.Single(host.Writer.Subjects));
        Assert.Equal("Running", await ReadStateAsync(host.GetCheckpointPath(automation)));
    }

    [Fact]
    public async Task WhenTheAutomationIsReloaded_ThenTheNewInstanceStartsFromTheFinalCheckpointOfTheOldOne()
    {
        // Arrange
        await using var host = await HostedAutomationTestHost.StartAsync();
        var oldAutomation = await host.AddAutomationAsync("Storm", Closer());
        host.Weather.Gust = 9;
        await oldAutomation.FlushAsync();
        host.Weather.Gust = 0;
        await oldAutomation.FlushAsync();
        var checkpointPath = host.GetCheckpointPath(oldAutomation);
        var runsWrittenBeforeTheReload = await ReadRunCountAsync(checkpointPath, "close");

        // The old instance stops only once its stalled run ends, after its stop was requested.
        host.Weather.Rain = 1;
        await AsyncTestHelpers.WaitUntilAsync(() => host.Blinds.IsStalled);
        host.Weather.Rain = 0;
        var newAutomation = host.CreateAutomation("Storm", Closer());
        newAutomation.DataDirectoryId = oldAutomation.DataDirectoryId;

        // Act
        // As storage reloads a changed file: the new instance takes the place of the old one, which is detached by it.
        host.Graph.Add("Storm", newAutomation);
        await AsyncTestHelpers.WaitUntilAsync(() => newAutomation.Runtime is not null);
        var statusWhileTheOldOneStops = newAutomation.Status;
        host.Blinds.EndStall();
        await HostedAutomationTestHost.WaitUntilRunningAsync(newAutomation);

        // Assert
        Assert.Null(runsWrittenBeforeTheReload);
        Assert.Equal(ServiceStatus.Starting, statusWhileTheOldOneStops);
        Assert.Equal(ServiceStatus.Stopped, oldAutomation.Status);
        Assert.Equal(1L, newAutomation.Rules["close"].RunCount);
        Assert.Equal(1L, newAutomation.Rules["stall"].RunCount);
        Assert.Equal(1L, await ReadRunCountAsync(checkpointPath, "close"));
    }

    [Fact]
    public async Task WhenTheContextHasNoSubjectDataFolders_ThenTheStateIsNotKeptAndAWarningIsLogged()
    {
        // Act
        await using var host = await AutomationTestHost.StartAsync(Washer(), keepsCheckpoints: false);

        // Assert
        Assert.Equal("Idle", host.Automation.CurrentState);
        Assert.Equal(ServiceStatus.Running, host.Automation.Status);
        Assert.Null(host.Automation.DataDirectoryId);
        Assert.Contains(host.Logger.Messages, message => message.Contains("is not kept across restarts", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFileSystemEntries(host.DataDirectory));
    }

    [Fact]
    public async Task WhenTheDataFolderCannotBeHandedOut_ThenTheAutomationShowsTheErrorAndRunsNoRules()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(Washer());
        await host.StopAsync();
        host.DataDirectories.Failure = new InvalidOperationException("The data folder id is declared twice.");

        // Act
        await ((IHostedService)host.Automation).StartAsync(CancellationToken.None);
        await host.Automation.ExecuteTask!;

        // Assert
        Assert.Equal(ServiceStatus.Error, host.Automation.Status);
        Assert.Equal("The data folder id is declared twice.", host.Automation.StatusMessage);
        Assert.False(host.Automation.IsRunningRules);
    }

    [Fact]
    public async Task WhenTheUnreadableCheckpointCannotBeMovedAside_ThenAValidConfigurationKeepsTheErrorUntilAReset()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")))));
        await host.StopAsync();
        var folder = Path.GetDirectoryName(host.CheckpointPath)!;
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(host.CheckpointPath, "{ \"currentState\": ");
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            await ((IHostedService)host.Automation).StartAsync(CancellationToken.None);
            await host.FlushAsync();
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // Act
        await host.SaveAsync();
        var statusAfterTheSave = host.Automation.Status;
        var contentAfterTheSave = await File.ReadAllTextAsync(host.CheckpointPath);
        await host.ResetAsync();

        // Assert
        Assert.Equal(ServiceStatus.Error, statusAfterTheSave);
        Assert.Equal("{ \"currentState\": ", contentAfterTheSave);
        Assert.Equal(ServiceStatus.Running, host.Automation.Status);
        Assert.NotEqual(contentAfterTheSave, await File.ReadAllTextAsync(host.CheckpointPath));
    }
}
