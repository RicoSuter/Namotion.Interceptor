using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace HomeBlaze.Plugins.StaticAssets;

/// <summary>
/// Answers a request for a static file of a plugin package, see
/// <see cref="PluginStaticAssetEndpointRouteBuilderExtensions.MapPluginStaticAssets"/>.
/// </summary>
internal static class PluginStaticAssetRequestHandler
{
    private const string FallbackContentType = "application/octet-stream";

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// Answers the request with the file at <paramref name="path"/> in the static web assets folder of
    /// <paramref name="package"/>, as <see cref="PluginStaticAssetEndpointRouteBuilderExtensions.MapPluginStaticAssets"/> describes.
    /// </summary>
    /// <param name="context">The context of the request.</param>
    /// <param name="staticAssets">The static web assets of the loaded plugins.</param>
    /// <param name="package">The route value of the package name.</param>
    /// <param name="path">The raw route value of the path in the package's static web assets folder.</param>
    public static async Task HandleAsync(HttpContext context, PluginStaticAssets staticAssets, string? package, string? path)
    {
        var response = context.Response;
        if (package is null ||
            !staticAssets.TryGetDirectory(package, out var directory) ||
            !TryGetFilePath(directory, path, out var filePath))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var file = new FileInfo(filePath);
        if (!file.Exists)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var lastModified = file.LastWriteTimeUtc;
        var entityTag = new EntityTagHeaderValue($"\"{lastModified.Ticks:x}-{file.Length:x}\"", isWeak: true);
        if (IsNotModified(context.Request, entityTag))
        {
            WriteHeaders(response, entityTag, lastModified);
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        var contentType = ContentTypes.TryGetContentType(filePath, out var knownContentType)
            ? WithCharset(knownContentType)
            : FallbackContentType;

        if (HttpMethods.IsHead(context.Request.Method))
        {
            WriteHeaders(response, entityTag, lastModified);
            response.ContentType = contentType;
            response.ContentLength = file.Length;
            return;
        }

        FileStream content;
        try
        {
            content = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        // The file was deleted after it was checked.
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await using (content)
        {
            WriteHeaders(response, entityTag, lastModified);
            response.ContentType = contentType;
            response.ContentLength = content.Length;
            await content.CopyToAsync(response.Body, context.RequestAborted);
        }
    }

    private static bool TryGetFilePath(string directory, string? path, [NotNullWhen(true)] out string? filePath)
    {
        filePath = null;
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains('\\'))
        {
            return false;
        }

        // A segment starting with a dot covers "..", "." and hidden files or folders.
        foreach (var segment in path.AsSpan().Split('/'))
        {
            if (path.AsSpan(segment).StartsWith('.'))
            {
                return false;
            }
        }

        var root = Path.GetFullPath(directory);
        if (!Path.EndsInDirectorySeparator(root))
        {
            root += Path.DirectorySeparatorChar;
        }

        var fullPath = Path.GetFullPath(Path.Combine(root, path));
        if (!fullPath.StartsWith(root, PathComparison))
        {
            return false;
        }

        filePath = fullPath;
        return true;
    }

    /// <summary>Gets a <c>text/*</c> content type with <c>charset=utf-8</c> when it names no charset, and any other type as given.</summary>
    private static string WithCharset(string contentType) => contentType switch
    {
        // The types of a plugin's styles and scripts are constants, so that serving them allocates no string.
        "text/css" => "text/css; charset=utf-8",
        "text/javascript" => "text/javascript; charset=utf-8",
        _ when contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Contains("charset=", StringComparison.OrdinalIgnoreCase) => contentType + "; charset=utf-8",
        _ => contentType
    };

    private static bool IsNotModified(HttpRequest request, EntityTagHeaderValue entityTag)
    {
        foreach (var candidate in request.GetTypedHeaders().IfNoneMatch)
        {
            if (candidate.Equals(EntityTagHeaderValue.Any) || candidate.Compare(entityTag, useStrongComparison: false))
            {
                return true;
            }
        }

        return false;
    }

    private static void WriteHeaders(HttpResponse response, EntityTagHeaderValue entityTag, DateTime lastModified)
    {
        var headers = response.GetTypedHeaders();
        headers.ETag = entityTag;
        headers.LastModified = new DateTimeOffset(lastModified, TimeSpan.Zero);

        // Revalidated on every request, so that the files of an updated plugin show after the next page load.
        response.Headers.CacheControl = "no-cache";
        response.Headers.XContentTypeOptions = "nosniff";
    }
}
