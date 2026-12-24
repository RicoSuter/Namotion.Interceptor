using System.Text;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control.Saving;

public sealed class ControlStoreTests : IDisposable
{
    private const string Path = "/Garage/Chargers[Left #1].json";

    private static readonly SavedLoad Load = new()
    {
        DevicePath = Path,
        SerialNumber = "123",
        ManagerPath = "/Energy",
        LoadName = "Car",
        ReportingDelay = TimeSpan.FromMinutes(3),
        Changes = "{\"a\":1}",
        SetpointKind = LoadSetpointKind.Power,
        SetpointPower = 4140m,
        SentAt = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero),
        IsKeptOff = true
    };

    private readonly TestDataDirectory _data = new();

    [Fact]
    public void WhenALoadIsSaved_ThenANewStoreHasIt()
    {
        // Act
        new ControlStore(_data.DataDirectory).Save(Load);

        // Assert
        var store = new ControlStore(_data.DataDirectory);
        Assert.Equal(Load with { Revision = 1 }, store.FindLoad(Path));
        Assert.Equal([Path], store.Loads.Select(load => load.DevicePath));
    }

    [Fact]
    public void WhenAKnownChargerReportsItsNumberAndTheDiskIsFull_ThenOnlyTheFileByPathIsDeleted()
    {
        // Arrange
        var isFull = false;
        var store = new ControlStore(_data.DataDirectory, (path, content) =>
        {
            Assert.False(isFull, "Nothing has to be written.");
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        });
        store.Save(new SavedCharger { DevicePath = Path, DeviceKind = "Charger", SerialNumber = "1" });
        store.Save(new SavedCharger { DevicePath = Path });

        // Act
        isFull = true;
        store.AddSerialNumber(Path, "Charger", "Charger:1");

        // Assert
        Assert.Equal("1", Assert.Single(store.Chargers).SerialNumber);
        Assert.Single(_data.GetChargerFiles());
    }

    [Fact]
    public void WhenNothingMustBeUndone_ThenTheFileIsDeleted()
    {
        // Arrange
        var store = new ControlStore(_data.DataDirectory);
        store.Save(Load);

        // Act
        store.Save(Load with { Changes = string.Empty });

        // Assert
        Assert.Empty(_data.GetDeviceFiles());
        Assert.Null(store.FindLoad(Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"devicePath\":\"/Car\"")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"devicePath\":\"/Car\",\"revision\":\"x\"}")]
    public void WhenAFileIsCutOff_ThenTheDeviceStillCountsAsSteered(string content)
    {
        // Arrange
        new ControlStore(_data.DataDirectory).Save(Load);
        File.WriteAllText(_data.GetDeviceFiles().Single(), content);

        // Act
        var load = new ControlStore(_data.DataDirectory).FindLoad(Path);

        // Assert
        Assert.True(load!.HasChanges);
        Assert.False(load.IsKeptOff);
        Assert.Null(load.SetpointKind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAPowerFailureLosesTheMoveOfTheNewFile_ThenItsTemporaryFileCounts(bool hasLastFile)
    {
        // Arrange: the second write has only left its temporary file.
        var store = new ControlStore(_data.DataDirectory);
        store.Save(Load);
        var file = _data.GetDeviceFiles().Single();
        var last = File.ReadAllBytes(file);
        store.Save(Load with { SetpointPower = 6900m });
        File.Move(file, $"{file}.{Guid.NewGuid():N}.tmp");
        if (hasLastFile)
        {
            File.WriteAllBytes(file, last);
        }

        // Act
        var restarted = new ControlStore(_data.DataDirectory);

        // Assert: and the next write cleans up.
        Assert.Equal(6900m, restarted.FindLoad(Path)!.SetpointPower);
        restarted.Save(Load with { SetpointPower = 8280m });
        Assert.Single(_data.GetDeviceFiles());
        Assert.Equal(8280m, new ControlStore(_data.DataDirectory).FindLoad(Path)!.SetpointPower);
    }

    [Fact]
    public void WhenTheHostCrashesWhileWriting_ThenTheLastFileCounts()
    {
        // Arrange
        new ControlStore(_data.DataDirectory).Save(Load);
        File.WriteAllText($"{_data.GetDeviceFiles().Single()}.{Guid.NewGuid():N}.tmp", "{\"devicePa");

        // Act
        var load = new ControlStore(_data.DataDirectory).FindLoad(Path);

        // Assert
        Assert.Equal(Load with { Revision = 1 }, load);
    }

    [Fact]
    public void WhenThePathIsTooLongForAFileName_ThenTheDeviceIsStillSaved()
    {
        // Arrange: two that only differ at their ends.
        var path = $"/{string.Join('/', Enumerable.Repeat("Geräte im Keller", 30))}";
        var store = new ControlStore(_data.DataDirectory);

        // Act
        store.Save(Load with { DevicePath = path + "/First" });
        store.Save(Load with { DevicePath = path + "/Second", SetpointPower = 6900m });
        var file = _data.GetDeviceFiles()[0];
        File.Move(file, $"{file}.{Guid.NewGuid():N}.tmp");

        // Assert: also from a temporary file.
        var restarted = new ControlStore(_data.DataDirectory);
        Assert.Equal((4140m, 6900m), (restarted.FindLoad(path + "/First")!.SetpointPower, restarted.FindLoad(path + "/Second")!.SetpointPower));
        Assert.All(restarted.Loads.ToArray(), load => restarted.Delete(load.DevicePath));
        Assert.Empty(_data.GetDeviceFiles());
    }

    [Fact]
    public void WhenTheFileOfALongPathIsDamaged_ThenItIsIgnored()
    {
        // Arrange: nothing tells which device it belongs to.
        new ControlStore(_data.DataDirectory).Save(Load with { DevicePath = "/" + new string('x', 300) });
        File.WriteAllText(_data.GetDeviceFiles().Single(), "{");

        // Act
        var store = new ControlStore(_data.DataDirectory);

        // Assert
        Assert.Empty(store.Loads);
    }

    [Fact]
    public void WhenAnotherFileIsInTheFolder_ThenItIsIgnored()
    {
        // Arrange
        Directory.CreateDirectory(_data.DevicesDirectory);
        File.WriteAllBytes(System.IO.Path.Combine(_data.DevicesDirectory, ".DS_Store"), Encoding.UTF8.GetBytes("x"));

        // Act
        var store = new ControlStore(_data.DataDirectory);

        // Assert
        Assert.Empty(store.Loads);
    }

    [Fact]
    public void WhenALevelIsSaved_ThenANewStoreHasIt()
    {
        // Arrange
        var level = new SavedCharger
        {
            DevicePath = Path,
            VehicleName = "Small",
            PluggedInAt = Load.SentAt,
            Energy = [new EnergyPoint(Load.SentAt!.Value, 100m)],
            State = new() { PluggedInAt = Load.SentAt, Reading = new(0.4m, Load.SentAt.Value), RequestsFastPower = true }
        };

        // Act
        new ControlStore(_data.DataDirectory).Save(level);

        // Assert
        var saved = new ControlStore(_data.DataDirectory).FindCharger(Path)!;
        Assert.Equal((level.VehicleName, level.PluggedInAt, level.State), (saved.VehicleName, saved.PluggedInAt, saved.State));
        Assert.Equal(level.Energy, saved.Energy);
    }

    public void Dispose() => _data.Dispose();
}
