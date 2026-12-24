using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// The records of devices in a folder with one file for each. A write replaces a file so that a crash leaves the last or the new content. Thread-safe.
/// </summary>
/// <remarks>
/// Moving the new file over the last one can get lost with a power failure, which leaves the new content under its temporary name. So temporary files that
/// are found are read as well, and the latest content counts.
/// </remarks>
internal sealed class DeviceFiles<T>
    where T : DeviceRecord
{
    private const string Extension = ".json";

    // A file name has at most 255 bytes, also the one of a temporary file. An escaped key has no '#'.
    private const int MaximumNameLength = 200;
    private const int HashLength = 64;
    private const char HashSeparator = '#';

    // What a temporary file has after the name of its target, see AtomicFile.
    private const int TemporaryEndLength = 1 + 32 + 4;

    private readonly Lock _lock = new();
    private readonly string _directory;
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Action<string, byte[]> _writeFile;
    private readonly ConcurrentDictionary<string, T> _records;

    /// <summary>
    /// Reads the files of all devices.
    /// </summary>
    /// <param name="directory">The folder, which does not have to exist.</param>
    /// <param name="typeInfo">How the content is serialized.</param>
    /// <param name="writeFile">Replaces a file as a whole, so that a crash leaves the last or the new content.</param>
    /// <param name="createUnreadable">Creates the record for the key of a file that cannot be read, or null without one.</param>
    /// <exception cref="IOException">The folder or a file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or a file cannot be read.</exception>
    public DeviceFiles(string directory, JsonTypeInfo<T> typeInfo, Action<string, byte[]> writeFile, Func<string, T?> createUnreadable)
    {
        (_directory, _typeInfo, _writeFile) = (directory, typeInfo, writeFile);
        _records = new ConcurrentDictionary<string, T>(
            from file in ReadAll() let record = file.Value ?? createUnreadable(file.Key) where record is not null select KeyValuePair.Create(file.Key, record),
            DeviceIdentity.PathComparer);
    }

    /// <summary>
    /// The records of all devices.
    /// </summary>
    public ICollection<T> Records => _records.Values;

    /// <summary>
    /// Finds the record of a device, or null without one.
    /// </summary>
    public T? Find(string key) => _records.GetValueOrDefault(key);

    /// <summary>
    /// Writes the record of a device.
    /// </summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Save(T record)
    {
        lock (_lock)
        {
            var path = GetFilePath(record.Key);
            var next = (T)((DeviceRecord)record with { Revision = (Find(record.Key)?.Revision ?? 0) + 1 });
            _writeFile(path, JsonSerializer.SerializeToUtf8Bytes(next, _typeInfo));
            DeleteTemporaryFiles(path);
            _records[record.Key] = next;
        }
    }

    /// <summary>
    /// Deletes the record of a device, if there is one.
    /// </summary>
    /// <exception cref="IOException">The file cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be deleted.</exception>
    public void Delete(string key)
    {
        lock (_lock)
        {
            if (_records.ContainsKey(key) && Directory.Exists(_directory))
            {
                var path = GetFilePath(key);
                DeleteTemporaryFiles(path);
                File.Delete(path);
            }

            _records.TryRemove(key, out _);
        }
    }

    /// <summary>
    /// Continues with the serial number of a device that was only known by its path before.
    /// </summary>
    /// <param name="devicePath">The canonical path of the device.</param>
    /// <param name="kind">The kind of the device.</param>
    /// <param name="key">Its key with the serial number.</param>
    /// <param name="combine">Adds the record by path, the second one, to one that was already saved with the number.</param>
    /// <exception cref="IOException">A file cannot be written or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be written or deleted.</exception>
    public void AddSerialNumber(string devicePath, string kind, string key, Func<T, T, T> combine)
    {
        if (Find(devicePath) is { } record && (record.DeviceKind ?? kind) == kind)
        {
            var (savedKind, serialNumber, _) = DeviceIdentity.ParseKey(key);
            var known = Find(key);
            var next = known is null ? (T)((DeviceRecord)record with { DeviceKind = savedKind, SerialNumber = serialNumber }) : combine(known, record);
            if (next != known)
            {
                Save(next);
            }

            Delete(devicePath);
        }
    }

    // The key of each device with its content, or null for a content that cannot be read. Without one whose key was too long for the name of its file: then
    // only the content tells which device it is.
    private Dictionary<string, T?> ReadAll()
    {
        var records = new Dictionary<string, T?>(DeviceIdentity.PathComparer);
        foreach (var file in Directory.Exists(_directory) ? Directory.EnumerateFiles(_directory) : [])
        {
            if (FindName(Path.GetFileName(file)) is { } name)
            {
                var record = Read(file);
                Add(records, GetKey(name, record), record);
            }
        }

        return records;
    }

    // No platform has a problem with what is left, and the name says which device a damaged file belongs to.
    private string GetFilePath(string key)
    {
        var name = Uri.EscapeDataString(key);
        if (name.Length > MaximumNameLength)
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            name = $"{name[..(MaximumNameLength - HashLength - 1)]}{HashSeparator}{hash}";
        }

        return Path.Combine(_directory, name + Extension);
    }

    // The latest one counts, and any that can be read more than one that cannot.
    private static void Add(Dictionary<string, T?> records, string? key, T? record)
    {
        if (key is not null && (!records.TryGetValue(key, out var other) || other is null || record?.Revision > other.Revision))
        {
            records[key] = record;
        }
    }

    // The name without the extension, also for a temporary file. Null for a file of something else.
    private static string? FindName(string fileName)
    {
        // A key can end with the extension as well.
        var name = fileName.EndsWith(Extension, StringComparison.Ordinal) ? fileName : fileName[..Math.Max(0, fileName.Length - TemporaryEndLength)];
        return name.EndsWith(Extension, StringComparison.Ordinal) && (name == fileName || AtomicFile.IsTemporaryFile(fileName, name))
            ? name[..^Extension.Length]
            : null;
    }

    private static string? GetKey(string name, T? record) =>
        name.Contains(HashSeparator, StringComparison.Ordinal) ? record?.Key : Uri.UnescapeDataString(name);

    private T? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(file), _typeInfo) is { DevicePath.Length: > 0, Revision: > 0 } record ? record : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void DeleteTemporaryFiles(string path)
    {
        var fileName = Path.GetFileName(path);
        foreach (var file in Directory.EnumerateFiles(_directory, "*.tmp"))
        {
            if (AtomicFile.IsTemporaryFile(Path.GetFileName(file.AsSpan()), fileName))
            {
                File.Delete(file);
            }
        }
    }
}
