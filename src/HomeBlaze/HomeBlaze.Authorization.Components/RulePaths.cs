using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Components;

/// <summary>
/// The paths of members and subjects as the path patterns of rules spell them, and the members a rule can select.
/// </summary>
internal static class RulePaths
{
    /// <summary>
    /// Gets the path of a member as path patterns match it, such as <c>Devices/Kitchen/Temperature</c>, or null when
    /// its subject has no path from <paramref name="root"/>. Of a subject with several paths, the shortest is given.
    /// </summary>
    public static string? GetMemberPath(RegisteredSubjectProperty member, PathProviderBase pathProvider, IInterceptorSubject? root)
    {
        if (GetSubjectPath(member.Parent, pathProvider, root) is not { } subjectPath)
        {
            return null;
        }

        var segment = GetSegment(member, pathProvider);
        return subjectPath.Length == 0 ? segment : string.Concat(subjectPath, pathProvider.PathSeparator.ToString(), segment);
    }

    /// <summary>
    /// Gets the segment of a member as the policy names it: the provider's segment, or the browse name when the provider
    /// excludes the member.
    /// </summary>
    public static string GetSegment(RegisteredSubjectProperty member, PathProviderBase pathProvider) =>
        pathProvider.TryGetPropertySegment(member, out var segment) ? segment : member.BrowseName;

    /// <summary>
    /// Gets the pattern a path picked in the subject tree, a canonical path, starts as: <c>/**</c> appended to the path of
    /// a subject or of a member that can hold subjects, so that it covers what is below, and <c>**</c> for the root; the
    /// path of any other member, as patterns spell it; or the path as given, without its leading separator, when it
    /// names neither.
    /// </summary>
    public static string GetPickedPattern(string path, SubjectPathResolver pathResolver, PathProviderBase pathProvider)
    {
        var root = pathResolver.ResolveSubject("/", PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);
        var separator = pathProvider.PathSeparator.ToString();
        if (pathResolver.ResolveSubject(path, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted)?.TryGetRegisteredSubject() is { } subject &&
            GetSubjectPath(subject, pathProvider, root) is { } subjectPath)
        {
            return subjectPath.Length == 0 ? "**" : string.Concat(subjectPath, separator, "**");
        }

        if (ResolveMember(path, pathResolver) is { } member && GetMemberPath(member, pathProvider, root) is { } memberPath)
        {
            return member.CanContainSubjects ? string.Concat(memberPath, separator, "**") : memberPath;
        }

        return path.StartsWith('/') ? path[1..] : path;
    }

    /// <summary>
    /// Gets whether a pattern matches every member, as no paths do: <c>**</c>, optionally repeated and followed by one
    /// segment of stars only, such as <c>**/*</c> or <c>**/***</c>.
    /// </summary>
    public static bool MatchesEveryMember(string pattern, PathProviderBase pathProvider)
    {
        var segments = pattern.Split(pathProvider.PathSeparator);
        var last = segments.Length - 1;
        for (var index = 0; index < last; index++)
        {
            if (segments[index] != "**")
            {
                return false;
            }
        }

        return segments[last] == "**" || (last > 0 && segments[last].Length > 0 && segments[last].AsSpan().TrimStart('*').IsEmpty);
    }

    /// <summary>
    /// Gets the member that a canonical path names, as the subject tree writes it: the path of its subject, a slash and
    /// the member's name; or null.
    /// </summary>
    private static RegisteredSubjectProperty? ResolveMember(string path, SubjectPathResolver pathResolver)
    {
        var separatorIndex = path.LastIndexOf('/');
        if (separatorIndex < 0 || separatorIndex == path.Length - 1)
        {
            return null;
        }

        var subjectPath = separatorIndex == 0 ? "/" : path[..separatorIndex];
        return pathResolver.ResolveSubject(subjectPath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted)?.TryGetRegisteredSubject()?.TryGetProperty(path[(separatorIndex + 1)..]);
    }

    /// <summary>
    /// Gets whether the member is a registry attribute that marks a property as state or configuration, which describes
    /// the property to HomeBlaze rather than holding data of the device. Metadata is no marker, as rules can target it.
    /// </summary>
    public static bool IsMarker(RegisteredSubjectProperty member) =>
        member.IsAttribute && member.AttributeMetadata.AttributeName is KnownAttributes.State or KnownAttributes.Configuration;

    // The path from the root as patterns spell it, without a leading separator, empty for the root, or null when it has none.
    private static string? GetSubjectPath(RegisteredSubject subject, PathProviderBase pathProvider, IInterceptorSubject? root)
    {
        if (ReferenceEquals(subject.Subject, root))
        {
            return string.Empty;
        }

        // The shortest, as a path through the subject itself, which no rule matches, is longer than the one it extends.
        return subject.Parents
            .Select(parent => parent.Property.TryGetPath(pathProvider, root, parent.Index))
            .OfType<string>()
            .MinBy(path => path.Length);
    }
}
