using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace HomeBlaze.Plugins.StaticAssets;

/// <summary>
/// Answers a request for a static file of a plugin package, as
/// <see cref="PluginStaticAssetEndpointRouteBuilderExtensions.MapPluginStaticAssets"/> describes.
/// </summary>
internal static class PluginStaticAssetRequestHandler
{
    private const string FallbackContentType = "application/octet-stream";

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static async Task HandleAsync(HttpContext context, PluginStaticAssets staticAssets, string? package, string? path)
    {
        var request = context.Request;
        var response = context.Response;
        if (package is null ||
            !staticAssets.TryGetDirectory(package, out var directory) ||
            GetFile(directory, path) is not { Exists: true } file)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var lastModified = file.LastWriteTimeUtc;
        var entityTag = new EntityTagHeaderValue($"\"{lastModified.Ticks:x}-{file.Length:x}\"", isWeak: true);
        if (IsNotModified(request, entityTag))
        {
            WriteHeaders(response, entityTag, lastModified);
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        FileStream? content = null;
        if (!HttpMethods.IsHead(request.Method))
        {
            try
            {
                content = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            // The file was deleted after it was checked.
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
        }

        await using (content)
        {
            WriteHeaders(response, entityTag, lastModified);
            response.ContentType = ContentTypes.TryGetContentType(file.FullName, out var contentType)
                ? WithCharset(contentType)
                : FallbackContentType;
            response.ContentLength = content?.Length ?? file.Length;
            if (content is not null)
            {
                await content.CopyToAsync(response.Body, context.RequestAborted);
            }
        }
    }

    private static FileInfo? GetFile(string directory, string? path)
    {
        // The path is the raw route value and is never unescaped, so "%2F" is no separator. A segment starting with a
        // dot covers "..", "." and hidden files or folders.
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains('\\') ||
            path.StartsWith('.') || path.Contains("/.", StringComparison.Ordinal))
        {
            return null;
        }

        var root = Path.GetFullPath(directory);
        if (!Path.EndsInDirectorySeparator(root))
        {
            root += Path.DirectorySeparatorChar;
        }

        var fullPath = Path.GetFullPath(Path.Combine(root, path));
        return fullPath.StartsWith(root, PathComparison) ? new FileInfo(fullPath) : null;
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
