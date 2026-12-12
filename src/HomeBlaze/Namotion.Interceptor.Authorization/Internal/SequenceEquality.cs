using System.Collections.Immutable;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Element-wise equality of immutable arrays for the value equality of records.</summary>
internal static class SequenceEquality
{
    public static bool AreEqual<T>(ImmutableArray<T> left, ImmutableArray<T> right, IEqualityComparer<T>? comparer = null)
        => left.AsSpan().SequenceEqual(right.AsSpan(), comparer);

    public static void AddTo<T>(ref HashCode hash, ImmutableArray<T> array, IEqualityComparer<T>? comparer = null)
    {
        hash.Add(array.Length);
        foreach (var item in array)
        {
            hash.Add(item, comparer);
        }
    }
}
