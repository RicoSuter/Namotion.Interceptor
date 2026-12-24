using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Numerics;

namespace Namotion.Interceptor.Authorization.Internal.Compilation;

/// <summary>
/// The opt-in tags of a definition, a bit each in their order, compared ignoring case as rules match tags. An allow rule
/// covers a member only when it names every opt-in tag of the member.
/// </summary>
internal sealed class OptInTags
{
    public const int MaxCount = 64;

    private readonly FrozenDictionary<string, ulong> _bits;
    private readonly string[] _names;

    // A bit per length, modulo 64, of the opt-in tags; strings equal ignoring case have equal lengths, so a tag whose
    // bit is clear is no opt-in tag and needs no lookup.
    private readonly ulong _lengths;

    private OptInTags(FrozenDictionary<string, ulong> bits, string[] names)
    {
        _bits = bits;
        _names = names;
        foreach (var name in names)
        {
            _lengths |= 1UL << name.Length;
        }
    }

    /// <summary>Assigns the bits of validated tags; null when there are none, so a definition without opt-in tags skips the check.</summary>
    /// <exception cref="AuthorizationException">There are more than 64 opt-in tags.</exception>
    public static OptInTags? Create(ImmutableArray<string> tags)
    {
        if (tags.IsDefaultOrEmpty)
        {
            return null;
        }

        var bits = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        foreach (var tag in tags)
        {
            if (bits.ContainsKey(tag))
            {
                continue;
            }

            if (names.Count == MaxCount)
            {
                throw new AuthorizationException($"At most {MaxCount} opt-in tags are supported.");
            }

            bits.Add(tag, 1UL << names.Count);
            names.Add(tag);
        }

        return new OptInTags(bits.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase), [.. names]);
    }

    /// <summary>Whether <paramref name="tag"/> is an opt-in tag.</summary>
    public bool Contains(string tag) => _bits.ContainsKey(tag);

    /// <summary>Gets the bits of the opt-in tags among <paramref name="tags"/>.</summary>
    public ulong GetBits(ReadOnlySpan<string> tags)
    {
        var bits = 0UL;
        foreach (var tag in tags)
        {
            if ((_lengths & (1UL << tag.Length)) != 0)
            {
                bits |= GetBit(tag);
            }
        }

        return bits;
    }

    // A tag is usually the instance the definition declared, so comparing references finds it without hashing.
    private ulong GetBit(string tag)
    {
        var names = _names;
        for (var i = 0; i < names.Length; i++)
        {
            if (ReferenceEquals(names[i], tag))
            {
                return 1UL << i;
            }
        }

        return _bits.GetValueOrDefault(tag);
    }

    /// <summary>Gets the name, as declared, of the opt-in tag of the lowest bit set in <paramref name="bits"/>, which must not be zero.</summary>
    public string GetName(ulong bits) => _names[BitOperations.TrailingZeroCount(bits)];
}
