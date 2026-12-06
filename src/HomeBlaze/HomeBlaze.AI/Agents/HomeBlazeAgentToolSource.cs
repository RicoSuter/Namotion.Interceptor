using HomeBlaze.AI.Mcp;
using Namotion.Interceptor;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Mcp.Tools;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Creates the HomeBlaze MCP tools for agents with <see cref="HomeBlazeMcpConfigurationFactory.Create"/>.
/// </summary>
internal sealed class HomeBlazeAgentToolSource : IAgentToolSource
{
    private readonly IServiceProvider _serviceProvider;

    public HomeBlazeAgentToolSource(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public IReadOnlyList<McpToolInfo> CreateTools(bool isReadOnly, IMcpAccessPolicy accessPolicy)
    {
        var rootSubjectProvider = () => HomeBlazeMcpConfigurationFactory.GetLoadedRoot(_serviceProvider);
        var configuration = HomeBlazeMcpConfigurationFactory.Create(_serviceProvider, rootSubjectProvider, isReadOnly, accessPolicy);
        return new McpToolFactory(rootSubjectProvider, configuration).CreateTools();
    }

    public Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy)
    {
        var root = HomeBlazeMcpConfigurationFactory.GetLoadedRoot(_serviceProvider);
        return CreateReadCheck(HomeBlazeMcpConfigurationFactory.Create(_serviceProvider, () => root, isReadOnly: true, accessPolicy), root);
    }

    /// <summary>
    /// Creates the check of <see cref="IAgentToolSource.CreateReadCheck"/> for tools with <paramref name="configuration"/>
    /// over <paramref name="root"/>.
    /// </summary>
    internal static Func<RegisteredSubjectProperty, bool> CreateReadCheck(McpServerConfiguration configuration, IInterceptorSubject root)
    {
        var registeredRoot = root.TryGetRegisteredSubject();
        return property =>
            registeredRoot is not null &&
            property.TryGetPath(configuration.PathProvider, root) is { } path &&
            configuration.TryGetReadableProperty(registeredRoot, path) is { Index: null } resolved &&
            ReferenceEquals(resolved.Property, property);
    }
}
