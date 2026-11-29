using System.Text;
using HomeBlaze.Abstractions;
using Namotion.Interceptor;

namespace Namotion.Devices.Matter.HomeBlaze;

/// <summary>Builds the links of the Matter components.</summary>
internal static class MatterLinks
{
    /// <summary>
    /// Gets the matterjs-server dashboard for a <c>ws://</c> server URL: plain HTTP on the same host and port, with the
    /// server URL in the <c>url</c> query parameter, which fills in the dashboard's prompt for the WebSocket URL. A Unix
    /// socket serves no dashboard to the browser, and any other URL gives null.
    /// </summary>
    public static string? GetDashboardUrl(string? serverUrl)
        => Uri.TryCreate(serverUrl, UriKind.Absolute, out var url) && url.Scheme == "ws"
            ? new UriBuilder(Uri.UriSchemeHttp, url.Host, url.Port) { Query = "url=" + Uri.EscapeDataString(url.AbsoluteUri) }.Uri.AbsoluteUri
            : null;

    /// <summary>Gets the subject browser at a subject, or null while the subject has no path.</summary>
    public static string? GetBrowserUrl(IInterceptorSubject subject)
    {
        if (subject.Context.TryGetService<ISubjectPathResolver>()?.GetPath(subject, PathStyle.Route) is not { } routePath)
        {
            return null;
        }

        var url = new StringBuilder("/browser");
        foreach (var segment in routePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            url.Append('/').Append(Uri.EscapeDataString(segment));
        }

        return url.ToString();
    }
}
