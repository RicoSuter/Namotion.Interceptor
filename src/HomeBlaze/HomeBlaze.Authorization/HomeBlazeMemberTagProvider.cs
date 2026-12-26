using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization;

/// <summary>
/// Tags members from the HomeBlaze markers, see <see cref="MemberTags"/>: state, configuration and secrets, queries,
/// operations and whether they require confirmation, a user interface or administration, properties holding subjects,
/// attributes and metadata, every member of an <see cref="Authorization"/>, a <see cref="Role"/> or a <see cref="User"/>
/// as access control, and every member of an agent (<see cref="IAgentPrincipal"/>) that is not configuration as agent
/// chat. A method marked <see cref="QueryAttribute.IsUnfiltered"/> is tagged <see cref="MemberTags.Unfiltered"/> besides
/// <see cref="MemberTags.Query"/>.
/// </summary>
/// <remarks>
/// Thread-safe; returns a shared array per combination of tags. The tags of a member are
/// cached until an attribute is added to it. Only a property of type <see cref="MethodMetadata"/> is read.
/// </remarks>
public sealed class HomeBlazeMemberTagProvider : IMemberTagProvider
{
    private static readonly string[]?[] TagsByMarkers = new string[]?[1 << MemberTags.All.Length];

    // In the order of MemberTags.All, whose tag of each bit is given.
    [Flags]
    private enum Markers
    {
        None = 0,
        State = 1 << 0,
        Configuration = 1 << 1,
        Query = 1 << 2,
        Operation = 1 << 3,
        RequiresConfirmation = 1 << 4,
        Subjects = 1 << 5,
        Attribute = 1 << 6,
        Metadata = 1 << 7,
        RequiresUserInterface = 1 << 8,
        Administration = 1 << 9,
        Secret = 1 << 10,
        AccessControl = 1 << 11,
        AgentChat = 1 << 12,
        Unfiltered = 1 << 13
    }

    // The tags of each member with the number of its attributes when they were computed: markers are attributes
    // registered while a subject attaches, so a changed number computes them again.
    private static readonly ConditionalWeakTable<RegisteredSubjectProperty, CachedTags> TagsByMember = new();

    /// <inheritdoc />
    public ImmutableArray<string> OptOutTags => MemberTags.OptOut;

    /// <inheritdoc />
    public ImmutableArray<string> OptInTags => MemberTags.OptIn;

    /// <inheritdoc />
    public ImmutableArray<string> GetTags(RegisteredSubjectProperty member) => GetCachedTags(member);

    /// <summary>Gets whether <see cref="GetTags"/> tags the member <see cref="MemberTags.Secret"/>.</summary>
    internal static bool IsSecret(RegisteredSubjectProperty member) => GetCachedTags(member).Contains(MemberTags.Secret);

    private static ImmutableArray<string> GetCachedTags(RegisteredSubjectProperty member)
    {
        var attributeCount = member.Attributes.Length;
        if (TagsByMember.TryGetValue(member, out var cached) && cached.AttributeCount == attributeCount)
        {
            return cached.Tags;
        }

        var tags = GetSharedTags(GetMarkers(member));
        TagsByMember.AddOrUpdate(member, new CachedTags(tags, attributeCount));
        return tags;
    }

    /// <summary>
    /// Gets the tags of the metadata of <paramref name="subject"/>, or of its property when <paramref name="isAttribute"/>
    /// is true, as <see cref="GetTags"/> gives them once the member exists. Neither allocates nor caches anything per member.
    /// </summary>
    internal static ImmutableArray<string> GetMetadataTags(RegisteredSubject subject, bool isAttribute)
    {
        var markers = isAttribute ? Markers.Attribute | Markers.Metadata : Markers.Metadata;
        markers = subject.Subject is Authorization or Role or User ? markers | Markers.AccessControl : markers;
        return GetSharedTags(subject.Subject is IAgentPrincipal ? markers | Markers.AgentChat : markers);
    }

    private static ImmutableArray<string> GetSharedTags(Markers markers)
    {
        var index = (int)markers;
        return ImmutableCollectionsMarshal.AsImmutableArray(Volatile.Read(ref TagsByMarkers[index]) ?? CreateTags(index));
    }

    private static Markers GetMarkers(RegisteredSubjectProperty member)
    {
        var markers = Markers.None;
        if (member.TryGetAttribute(KnownAttributes.State) is not null)
        {
            markers |= Markers.State;
        }

        markers |= GetDeclaredConfigurationMarkers(member);

        markers |= GetMethodMarkers(member);

        if (member.CanContainSubjects)
        {
            markers |= Markers.Subjects;
        }

        if (member.IsAttribute)
        {
            markers |= Markers.Attribute;
        }

        if (member.IsMetadata())
        {
            markers |= Markers.Metadata;
        }

        if (member.Parent.Subject is Authorization or Role or User)
        {
            markers |= Markers.AccessControl;
        }

        // By the type of the subject rather than per member, so that a member added to an agent later is covered too.
        if (member.Parent.Subject is IAgentPrincipal && (markers & Markers.Configuration) == 0)
        {
            markers |= Markers.AgentChat;
        }

        return markers;
    }

    // Read from the declaration, which is there from the start, because the registry's configuration attribute is added
    // only after the subject is registered and a member of a subject that is still attaching is readable without it.
    private static Markers GetDeclaredConfigurationMarkers(RegisteredSubjectProperty member)
    {
        foreach (var attribute in member.ReflectionAttributes)
        {
            if (attribute is ConfigurationAttribute configuration)
            {
                return configuration.IsSecret ? Markers.Configuration | Markers.Secret : Markers.Configuration;
            }
        }

        return Markers.None;
    }

    // Only a property of the type that methods are registered with is read, so that a getter of another property, which
    // may be expensive or throw, is never called.
    private static Markers GetMethodMarkers(RegisteredSubjectProperty member)
    {
        if (member.Type != typeof(MethodMetadata) || member.GetValue() is not MethodMetadata method)
        {
            return Markers.None;
        }

        var markers = method.IsUnfiltered ? Markers.Unfiltered : Markers.None;
        if (method.Kind == MethodKind.Query)
        {
            return markers | Markers.Query;
        }

        markers |= method.RequiresConfirmation ? Markers.Operation | Markers.RequiresConfirmation : Markers.Operation;
        markers = method.RequiresUserInterface ? markers | Markers.RequiresUserInterface : markers;
        return method.RequiresAdministration ? markers | Markers.Administration : markers;
    }

    private static string[] CreateTags(int index)
    {
        var tags = new List<string>(MemberTags.All.Length);
        for (var bit = 0; bit < MemberTags.All.Length; bit++)
        {
            if ((index & (1 << bit)) != 0)
            {
                tags.Add(MemberTags.All[bit]);
            }
        }

        var created = tags.ToArray();
        return Interlocked.CompareExchange(ref TagsByMarkers[index], created, null) ?? created;
    }

    private sealed record CachedTags(ImmutableArray<string> Tags, int AttributeCount);
}
