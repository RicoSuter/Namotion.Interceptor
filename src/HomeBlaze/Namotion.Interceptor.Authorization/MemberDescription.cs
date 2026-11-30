using System.Collections.Immutable;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// Describes a member that is not in the registry, such as one that its first write adds, so that
/// <see cref="AuthorizationPolicy.IsAllowed(in MemberDescription, PermissionAction)"/> can decide about it without adding
/// it. The decision is the one about the added member when the description gives what the policy reads of that member.
/// </summary>
public readonly struct MemberDescription
{
    /// <param name="parent">The subject that would hold the member.</param>
    /// <param name="name">The name that member globs match, <c>Property@Attribute</c> for an attribute.</param>
    /// <param name="tags">The tags the tag provider of the policy would give the member; never a default array.</param>
    /// <param name="segment">The segment the path provider of the policy would give the member, or its browse name when the provider would exclude it.</param>
    /// <exception cref="ArgumentException">The name or the segment is empty, or the tags are a default array.</exception>
    public MemberDescription(RegisteredSubject parent, string name, ImmutableArray<string> tags, string segment)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(segment);
        if (tags.IsDefault)
        {
            throw new ArgumentException("The tags are a default array; pass an empty array for a member without tags.", nameof(tags));
        }

        Parent = parent;
        Name = name;
        Tags = tags;
        Segment = segment;
    }

    internal RegisteredSubject? Parent { get; }

    internal string Name { get; }

    internal ImmutableArray<string> Tags { get; }

    internal string Segment { get; }
}
