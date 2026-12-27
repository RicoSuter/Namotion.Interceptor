using System.Globalization;
using System.Text.Json;
using HomeBlaze.Abstractions;

namespace HomeBlaze.Automation.Persistence;

/// <summary>
/// The checkpoint file of one automation, <see cref="FileName"/> in the data folder of the automation. Without a path
/// nothing is read or written. A write replaces the file atomically, so that also after a power loss it holds the old or
/// the new checkpoint and never a part of one. After <see cref="Abandon"/> the store writes, moves and deletes nothing.
/// </summary>
internal sealed class AutomationCheckpointStore(string? filePath)
{
    /// <summary>The name of the checkpoint file in the data folder of the automation.</summary>
    public const string FileName = "checkpoint.json";

    // Taken by every change of the file and by Abandon, so that no change is still running once Abandon returned.
    private readonly Lock _lock = new();
    private bool _isAbandoned;

    public string? FilePath { get; } = filePath;

    /// <summary>Creates the store of <see cref="FileName"/> in the data folder, or one without a path without a folder.</summary>
    public static AutomationCheckpointStore InDirectory(string? directory) =>
        new(directory is null ? null : Path.Combine(directory, FileName));

    /// <summary>
    /// Reads the checkpoint, or null when there is no path or no file. A store that is not abandoned first deletes the
    /// temporary files that an interrupted write left next to it, as far as it can.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be read.</exception>
    /// <exception cref="JsonException">The file holds no checkpoint.</exception>
    public AutomationCheckpoint? Read()
    {
        DeleteTemporaryFiles();
        if (FilePath is null || !File.Exists(FilePath))
        {
            return null;
        }

        return JsonSerializer.Deserialize(File.ReadAllText(FilePath), AutomationCheckpointJsonContext.Default.AutomationCheckpoint);
    }

    /// <summary>
    /// Renames the file to <c>{name}.unreadable-{timestamp}</c> next to it, so that a file that cannot be read is kept
    /// and not replaced by the next write; returns the new path, or null without a path or after <see cref="Abandon"/>.
    /// </summary>
    /// <exception cref="IOException">The file cannot be renamed.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be renamed.</exception>
    public string? MoveAside(DateTimeOffset now)
    {
        if (FilePath is null)
        {
            return null;
        }

        var target = $"{FilePath}.unreadable-{now.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}";
        lock (_lock)
        {
            if (_isAbandoned)
            {
                return null;
            }

            File.Move(FilePath, target);
        }

        return target;
    }

    /// <summary>Replaces the file with the checkpoint; does nothing without a path or after <see cref="Abandon"/>.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Write(AutomationCheckpoint checkpoint)
    {
        if (FilePath is null)
        {
            return;
        }

        lock (_lock)
        {
            if (!_isAbandoned)
            {
                AtomicFile.WriteAllBytes(FilePath, JsonSerializer.SerializeToUtf8Bytes(checkpoint, AutomationCheckpointJsonContext.Default.AutomationCheckpoint));
            }
        }
    }

    /// <summary>
    /// Has the store write, move and delete nothing from now on, so that a worker that outlived the stop of its automation
    /// changes the file no more. A change that runs when it is called has ended when it returns.
    /// </summary>
    public void Abandon()
    {
        lock (_lock)
        {
            _isAbandoned = true;
        }
    }

    private void DeleteTemporaryFiles()
    {
        if (Path.GetDirectoryName(FilePath) is not { } directory || !Directory.Exists(directory))
        {
            return;
        }

        var fileName = Path.GetFileName(FilePath);
        lock (_lock)
        {
            if (_isAbandoned)
            {
                return;
            }

            try
            {
                // The pattern only narrows the files down; the name decides, so that the temporary files of another
                // file whose name starts the same stay.
                foreach (var path in Directory.EnumerateFiles(directory, fileName + ".*"))
                {
                    if (AtomicFile.IsTemporaryFile(Path.GetFileName(path.AsSpan()), fileName))
                    {
                        File.Delete(path);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A leftover that cannot be deleted now is deleted at a later start; the checkpoint is read regardless.
            }
        }
    }
}
