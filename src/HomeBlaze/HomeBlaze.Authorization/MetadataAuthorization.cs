using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization;

/// <summary>
/// Decides about metadata, also about metadata that no write has added yet, without adding it: a permission check never
/// changes the graph.
/// </summary>
public static class MetadataAuthorization
{
    /// <summary>
    /// Whether the policy allows to write the metadata of the subject, or of its property
    /// <paramref name="propertyName"/>: decided about the member that holds the metadata or, while there is none, about
    /// the member that the first write adds. False when there can be no such metadata, see
    /// <see cref="MetadataTargets.CanHaveMetadata"/>.
    /// </summary>
    /// <remarks>
    /// Metadata that does not exist yet is described with its member name as the path segment, so the path provider of
    /// the policy must name existing metadata by its member name too.
    /// </remarks>
    public static bool CanWriteMetadata(this AuthorizationPolicy policy, RegisteredSubject subject, string? propertyName) =>
        IsAllowed(policy, subject, propertyName, PermissionAction.Write);

    /// <summary>
    /// Whether the policy allows to read the metadata, decided as <see cref="CanWriteMetadata"/> decides about writing it.
    /// </summary>
    internal static bool CanReadMetadata(this AuthorizationPolicy policy, RegisteredSubject subject, string? propertyName) =>
        IsAllowed(policy, subject, propertyName, PermissionAction.Read);

    private static bool IsAllowed(AuthorizationPolicy policy, RegisteredSubject subject, string? propertyName, PermissionAction action)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(subject);

        if (!MetadataTargets.CanHaveMetadata(subject, propertyName))
        {
            return false;
        }

        var name = MetadataValues.GetMemberName(propertyName);
        return subject.TryGetProperty(name) is { } member
            ? policy.IsAllowed(member, action)
            : policy.IsAllowed(Describe(subject, name, isAttribute: propertyName is not null), action);
    }

    // The name is also the segment, as the path provider of the rules names the member.
    private static MemberDescription Describe(RegisteredSubject subject, string name, bool isAttribute) =>
        new(subject, HomeBlazeMemberTagProvider.GetMetadataTags(subject, isAttribute), segment: name);
}
