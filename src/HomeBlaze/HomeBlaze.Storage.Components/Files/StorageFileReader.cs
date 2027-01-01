using HomeBlaze.Storage.Abstractions;
using MudBlazor;

namespace HomeBlaze.Storage.Components.Files;

/// <summary>Reads the text of a file for its editor.</summary>
internal static class StorageFileReader
{
    /// <summary>Reads the text, or returns null when the file is gone.</summary>
    public static async Task<string?> ReadTextAsync(IStorageFile file)
    {
        // Null for a file that is gone, although the signature does not say so.
        await using var stream = await file.ReadAsync(CancellationToken.None);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    /// <summary>
    /// Reads the text as <see cref="ReadTextAsync"/> does, and shows a message and returns null when the storage cannot
    /// read it, because a failure while an editor opens would end the circuit.
    /// </summary>
    public static async Task<string?> TryReadTextAsync(IStorageFile file, ISnackbar snackbar)
    {
        try
        {
            return await ReadTextAsync(file);
        }
        catch (Exception exception) when (MarkdownPageStructureEditor.IsStorageFailure(exception))
        {
            snackbar.Add($"{file.Name} could not be read. {exception.Message} Switch to View and back to try again.", Severity.Error);
            return null;
        }
    }
}
