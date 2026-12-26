using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Services;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Services.Navigation.Building;

/// <summary>
/// Reads the title, icon, location and alignment of navigation entries. A read that throws gives its default and is
/// logged once until a build reads the subject without failing.
/// </summary>
/// <remarks>Not thread-safe: one build at a time.</remarks>
internal sealed class NavigationEntryReader
{
    private readonly SubjectPathResolver _pathResolver;
    private readonly ILogger _logger;

    // The subjects whose navigation failed to read in the last completed build, and in this build.
    private HashSet<IInterceptorSubject> _failedSubjects = new(ReferenceEqualityComparer.Instance);
    private HashSet<IInterceptorSubject> _failingSubjects = new(ReferenceEqualityComparer.Instance);

    public NavigationEntryReader(SubjectPathResolver pathResolver, ILogger logger)
    {
        _pathResolver = pathResolver;
        _logger = logger;
    }

    /// <summary>Reads the title of <paramref name="subject"/>, or its default title when the read throws.</summary>
    public string ReadTitle(IInterceptorSubject subject, string key)
    {
        try
        {
            return subject.GetNavigationTitle(key);
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return subject.GetDefaultNavigationTitle(key);
        }
    }

    /// <summary>Reads the icon name of <paramref name="subject"/>, or the default one when the read throws.</summary>
    public string ReadIconName(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetNavigationIconName();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return SubjectNavigationExtensions.DefaultNavigationIconName;
        }
    }

    /// <summary>Reads the location of <paramref name="subject"/>, or the sidebar when the read throws.</summary>
    public NavigationLocation ReadLocation(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetNavigationLocation();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return NavigationLocation.NavBar;
        }
    }

    /// <summary>Reads the top bar alignment of <paramref name="subject"/>, or left when the read throws.</summary>
    public AppBarAlignment ReadAlignment(IInterceptorSubject subject)
    {
        try
        {
            return subject.GetAppBarAlignment();
        }
        catch (Exception exception)
        {
            OnReadFailed(subject, exception);
            return AppBarAlignment.Left;
        }
    }

    /// <summary>Completes a build after its last read: a failure logs again only after a build without one.</summary>
    public void CompleteBuild() => (_failedSubjects, _failingSubjects) = (_failingSubjects, _failedSubjects);

    /// <summary>Clears what this build read, also when it threw.</summary>
    public void Reset() => _failingSubjects.Clear();

    // A read runs code of the subject, so one that throws costs its entry only that value and not the whole tree. The
    // properties read before the throw stay followed, so that a change of one of them builds the entry again.
    private void OnReadFailed(IInterceptorSubject subject, Exception exception)
    {
        if (_failingSubjects.Add(subject) && !_failedSubjects.Contains(subject))
        {
            _logger.LogWarning(exception,
                "Failed to read the navigation of {Path} ({SubjectType}), which shows with defaults until it can be read.",
                _pathResolver.GetPath(subject, PathStyle.Canonical), subject.GetType().Name);
        }
    }
}
