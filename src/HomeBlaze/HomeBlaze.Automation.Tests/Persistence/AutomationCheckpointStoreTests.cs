using System.Text.Json;
using HomeBlaze.Automation.Persistence;

namespace HomeBlaze.Automation.Tests.Persistence;

public sealed class AutomationCheckpointStoreTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("automation-checkpoint").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void WhenACheckpointIsWritten_ThenItIsReadBackAndNoTemporaryFileRemains()
    {
        // Arrange
        var store = new AutomationCheckpointStore(Path.Combine(_directory, "Storm", AutomationCheckpointStore.FileName));
        var run = new RuleCheckpoint { RunCount = 3, LastRunOutcome = AutomationRunOutcome.DryRun, LastRunMessage = "Would run /Blinds/Close()" };
        var checkpoint = new AutomationCheckpoint
        {
            CurrentState = "Open",
            StateEnteredAt = new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.Zero),
            Rules = new Dictionary<string, RuleCheckpoint> { ["remind"] = run }
        };

        // Act
        store.Write(checkpoint);
        var read = store.Read();

        // Assert
        Assert.NotNull(read);
        Assert.Equal("Open", read.CurrentState);
        Assert.Equal(checkpoint.StateEnteredAt, read.StateEnteredAt);
        Assert.Equal(run, read.Rules["remind"]);
        Assert.Equal([store.FilePath!], Directory.GetFiles(Path.Combine(_directory, "Storm")));
        using var document = JsonDocument.Parse(File.ReadAllText(store.FilePath!));
        Assert.Equal("DryRun", document.RootElement.GetProperty("rules").GetProperty("remind").GetProperty("lastRunOutcome").GetString());
    }

    [Fact]
    public void WhenTheFileHoldsARunOutcomeThatNoLongerExists_ThenTheOutcomeIsReadAsNoneAndTheRestIsKept()
    {
        // Arrange
        var path = Path.Combine(_directory, "Storm", AutomationCheckpointStore.FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """
            {
              "currentState": "Open",
              "rules": {
                "retract": { "runCount": 3, "lastRunOutcome": "rejectedByGuard", "lastRunMessage": "Only if is false" },
                "close": { "runCount": 1, "lastRunOutcome": "succeeded" }
              }
            }
            """);

        // Act
        var checkpoint = new AutomationCheckpointStore(path).Read();

        // Assert
        Assert.Equal("Open", checkpoint?.CurrentState);
        Assert.Equal(3, checkpoint?.Rules["retract"].RunCount);
        Assert.Null(checkpoint?.Rules["retract"].LastRunOutcome);
        Assert.Equal(AutomationRunOutcome.Succeeded, checkpoint?.Rules["close"].LastRunOutcome);
    }

    [Fact]
    public void WhenThereIsNoFile_ThenNothingIsRead()
    {
        // Act
        var withoutFile = new AutomationCheckpointStore(Path.Combine(_directory, "Missing.json")).Read();
        var withoutPath = new AutomationCheckpointStore(null).Read();

        // Assert
        Assert.Null(withoutFile);
        Assert.Null(withoutPath);
    }

    [Fact]
    public void WhenAnInterruptedWriteLeftATemporaryFile_ThenTheStoreDeletesItWhenItReads()
    {
        // Arrange
        var folder = Path.Combine(_directory, "Storm");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, AutomationCheckpointStore.FileName);
        var store = new AutomationCheckpointStore(path);
        store.Write(new AutomationCheckpoint { CurrentState = "Open" });
        var leftover = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var ofAnotherFile = Path.Combine(folder, AutomationCheckpointStore.FileName + ".x.json." + Guid.NewGuid().ToString("N") + ".tmp");
        var unrelated = path + ".notes.tmp";
        foreach (var file in new[] { leftover, ofAnotherFile, unrelated })
        {
            File.WriteAllText(file, "{");
        }

        // Act
        var checkpoint = store.Read();

        // Assert
        Assert.Equal("Open", checkpoint?.CurrentState);
        Assert.False(File.Exists(leftover));
        Assert.True(File.Exists(ofAnotherFile));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void WhenTheStoreIsAbandoned_ThenItNoLongerWritesOrMovesTheFile()
    {
        // Arrange
        var path = Path.Combine(_directory, "Storm", AutomationCheckpointStore.FileName);
        var store = new AutomationCheckpointStore(path);
        store.Write(new AutomationCheckpoint { CurrentState = "Open" });

        // Act
        store.Abandon();
        store.Write(new AutomationCheckpoint { CurrentState = "Closed" });
        var movedTo = store.MoveAside(DateTimeOffset.UnixEpoch);

        // Assert
        Assert.Null(movedTo);
        Assert.Equal("Open", store.Read()?.CurrentState);
    }

    [Fact]
    public void WhenTheFileCannotBeReplaced_ThenTheWriteThrows()
    {
        // Arrange
        var path = Path.Combine(_directory, "Storm", AutomationCheckpointStore.FileName);
        Directory.CreateDirectory(path);
        var store = new AutomationCheckpointStore(path);

        // Act
        var exception = Record.Exception(() => store.Write(new AutomationCheckpoint()));

        // Assert
        Assert.True(exception is IOException or UnauthorizedAccessException, exception?.ToString());
    }
}
