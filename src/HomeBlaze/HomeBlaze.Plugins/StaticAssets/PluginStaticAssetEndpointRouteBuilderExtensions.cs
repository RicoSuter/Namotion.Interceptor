using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Plugins.StaticAssets;

/// <summary>
/// Maps the endpoint that serves the static files of the loaded plugins.
/// </summary>
public static class PluginStaticAssetEndpointRouteBuilderExtensions
{
    private static readonly string[] Methods = [HttpMethods.Get, HttpMethods.Head];

    /// <summary>
    /// Maps <c>GET</c> and <c>HEAD</c> <c>/_content/{package}/{**path}</c>, which serves the file at that path in the
    /// <c>staticwebassets</c> folder of a loaded plugin package (see <see cref="PluginStaticAssets"/>). A path that is
    /// empty, rooted, holds a backslash or a segment starting with a dot, or names no file in that folder is answered
    /// with 404. Every file is served with <c>Cache-Control: no-cache</c>, <c>X-Content-Type-Options: nosniff</c> and a
    /// weak ETag. A <c>text/*</c> content type is served with <c>charset=utf-8</c>. Files of the host mapped by
    /// <c>MapStaticAssets</c> take precedence.
    /// </summary>
    /// <returns>The builder of the endpoint, for example to require authorization.</returns>
    public static IEndpointConventionBuilder MapPluginStaticAssets(this IEndpointRouteBuilder endpoints)
    {
        var staticAssets = endpoints.ServiceProvider.GetRequiredService<PluginStaticAssets>();
        return endpoints.MapMethods("_content/{package}/{**path}", Methods, context =>
        {
            var routeValues = context.Request.RouteValues;
            return PluginStaticAssetRequestHandler.HandleAsync(
                context, staticAssets, routeValues["package"] as string, routeValues["path"] as string);
        });
    }
}
