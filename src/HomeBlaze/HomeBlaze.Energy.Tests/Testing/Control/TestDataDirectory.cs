using System.Text;
using HomeBlaze.Abstractions;

namespace HomeBlaze.Energy.Tests.Testing.Control;

/// <summary>A data directory that is deleted at the end.</summary>
internal sealed class TestDataDirectory : IDataDirectoryProvider, IDisposable
{
    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "EnergyControlTests", Guid.NewGuid().ToString("N"));

    /// <summary>The files of the devices.</summary>
    public string DevicesDirectory => Path.Combine(DataDirectory, "EnergyControl", "Devices");

    /// <summary>The files of the chargers that are known.</summary>
    public string[] GetChargerFiles() => Directory.GetFiles(Path.Combine(DataDirectory, "EnergyControl", "Chargers"));

    public string[] GetDeviceFiles() => Directory.Exists(DevicesDirectory) ? Directory.GetFiles(DevicesDirectory) : [];

    /// <summary>Copies all files, as they would be found after a crash now.</summary>
    public IReadOnlyDictionary<string, byte[]> TakeSnapshot() => Directory.Exists(DataDirectory)
        ? Directory.GetFiles(DataDirectory, "*", SearchOption.AllDirectories).ToDictionary(file => file, File.ReadAllBytes)
        : new Dictionary<string, byte[]>();

    public void Restore(IReadOnlyDictionary<string, byte[]> snapshot)
    {
        Dispose();
        foreach (var (file, content) in snapshot)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, content);
        }
    }

    /// <summary>Replaces a text in the names and contents of all files.</summary>
    public void Rename(string text, string newText) => Restore(TakeSnapshot().ToDictionary(
        file => file.Key.Replace(text, newText, StringComparison.Ordinal),
        file => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(file.Value).Replace(text, newText, StringComparison.Ordinal))));

    public void Dispose()
    {
        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}
