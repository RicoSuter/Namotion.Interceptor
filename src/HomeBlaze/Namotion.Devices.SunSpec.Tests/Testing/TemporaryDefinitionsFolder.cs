namespace Namotion.Devices.SunSpec.Tests.Testing;

/// <summary>
/// A temporary folder with the model definitions folder and its sibling block definitions folder, deleted on dispose.
/// </summary>
internal sealed class TemporaryDefinitionsFolder : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sunspec-definitions-{Guid.NewGuid():N}");

    public TemporaryDefinitionsFolder()
    {
        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(BlocksDirectory);
    }

    /// <summary>
    /// Gets the folder to configure as the model definitions folder.
    /// </summary>
    public string ModelsDirectory => Path.Combine(_root, "Models");

    /// <summary>
    /// Gets the block definitions folder the device derives from <see cref="ModelsDirectory"/>.
    /// </summary>
    public string BlocksDirectory => Path.Combine(_root, "Blocks");

    public void WriteBlockFile(string fileName, string content) => File.WriteAllText(Path.Combine(BlocksDirectory, fileName), content);

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
