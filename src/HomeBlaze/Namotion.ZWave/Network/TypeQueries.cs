using System.Collections.Immutable;

namespace Namotion.ZWave.Network;

/// <summary>
/// Bounds the Gets the interview and the refresh of the current values send one per type of a supported report, such as
/// one per sensor type, so that a malformed bit mask cannot cause hundreds of Gets.
/// </summary>
internal static class TypeQueries
{
    /// <summary>The most types of one supported report that are queried.</summary>
    public const int Maximum = 32;

    /// <summary>The types of a supported report this library defines, at most <see cref="Maximum"/>.</summary>
    public static IEnumerable<TType> SelectDefined<TType>(ImmutableArray<TType> types)
        where TType : struct, Enum =>
        types.Where(Enum.IsDefined).Distinct().Take(Maximum);

    /// <summary>The types of a supported report without a definition in this library, at most <see cref="Maximum"/>.</summary>
    public static IEnumerable<byte> Select(ImmutableArray<byte> types) => types.Distinct().Take(Maximum);
}
