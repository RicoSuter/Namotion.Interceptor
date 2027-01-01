using Namotion.Interceptor;

namespace HomeBlaze.Abstractions;

/// <summary>
/// Resolves subjects from paths and builds paths from subjects.
/// </summary>
public interface ISubjectPathResolver
{
    /// <summary>
    /// Gets the first of the paths that <see cref="GetPaths"/> gets, or null if the subject has no path.
    /// </summary>
    string? GetPath(IInterceptorSubject subject, PathStyle style);

    /// <summary>
    /// Gets the paths to the subject: <c>/</c> for the root, else one through each parent of the subject from which the
    /// root is reached without passing the subject itself, the shallowest first and, at equal depth, in parent order.
    /// Above that parent, a path goes through the first parent, in parent order, of each subject from which the root is
    /// reached without passing a subject already on the path, so a subject that is not reachable from the root has no path.
    /// While no root is set, a path goes through the first parent of each subject up to a subject without parents, and there
    /// is none through a parent whose chain of first parents passes the subject itself, a subject twice, or a subject that is
    /// not registered.
    /// </summary>
    IReadOnlyList<string> GetPaths(IInterceptorSubject subject, PathStyle style);

    /// <summary>
    /// Resolves a subject from a path for no viewer, so that it checks no permission.
    /// </summary>
    /// <param name="path">The path. A leading <c>/</c> starts at the root, <c>./</c> or no prefix at <paramref name="relativeTo"/>
    /// and <c>../</c> at its parent. Each segment is unescaped, so a path from a URL must still be escaped. A route value of
    /// ASP.NET Core is not: use <c>UrlPaths</c> of HomeBlaze.Services.</param>
    /// <param name="style">The style of the path.</param>
    /// <param name="relativeTo">The subject a relative path starts at, or null for the root, from which <c>../</c> leads nowhere.</param>
    /// <returns>The subject, or null if not found.</returns>
    IInterceptorSubject? ResolveSubject(string path, PathStyle style, IInterceptorSubject? relativeTo = null);
}
