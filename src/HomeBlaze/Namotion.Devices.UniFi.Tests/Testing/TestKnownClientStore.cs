using System.Collections.Concurrent;
using Namotion.Devices.UniFi.KnownClients;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// A known client store in memory. <see cref="Saved"/> records every file passed to <see cref="Save"/>, also one whose
/// save fails with <see cref="Failure"/>.
/// </summary>
internal sealed class TestKnownClientStore(KnownClientFile? initial = null) : IUniFiKnownClientStore
{
    private readonly ConcurrentQueue<KnownClientFile> _saved = new();

    internal bool IsCorrupt { get; init; }

    internal Exception? Failure { get; set; }

    internal IReadOnlyList<KnownClientFile> Saved => _saved.ToArray();

    internal int SaveCount => _saved.Count;

    internal KnownClientFile? LastSaved => _saved.LastOrDefault();

    public KnownClientFile Load(out bool isCorrupt)
    {
        isCorrupt = IsCorrupt;
        return initial ?? new KnownClientFile(null, []);
    }

    public void Save(KnownClientFile file)
    {
        _saved.Enqueue(file);
        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}
