using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The revision of the interview of each command class: what its static part asks and stores, and for Manufacturer
/// Specific, Version and Multi Channel what their command class step reads. The node cache stores the revision a command
/// class was interviewed in, and a restored command class of another revision is interviewed again, so that a later
/// library version reaches cached nodes without discarding the whole cache.
/// </summary>
internal static class InterviewRevisions
{
    /// <summary>The revision of every command class without an entry in <see cref="Changed"/>.</summary>
    public const int Initial = 1;

    // When the interview of a command class changes, raise its entry here (to 2 for the first change).
    private static readonly FrozenDictionary<ZWaveCommandClassId, int> Changed = FrozenDictionary<ZWaveCommandClassId, int>.Empty;

    /// <summary>The current revision of the interview of a command class.</summary>
    public static int Get(ZWaveCommandClassId commandClass) => Changed.GetValueOrDefault(commandClass, Initial);
}
