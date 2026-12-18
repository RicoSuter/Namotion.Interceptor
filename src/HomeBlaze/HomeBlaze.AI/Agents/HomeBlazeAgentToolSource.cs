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

    public Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy) =>
        CreateReadCheck(accessPolicy, HomeBlazeMcpConfigurationFactory.GetLoadedRoot(_serviceProvider));

    /// <summary>
    /// Creates the check of <see cref="IAgentToolSource.CreateReadCheck"/> for the tools over <paramref name="root"/>.
    /// </summary>
    internal static Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy, IInterceptorSubject root)
    {
        var configuration = HomeBlazeMcpConfigurationFactory.CreateReadConfiguration(accessPolicy);
        return property => IsReadableByPath(configuration, root, property);
    }

    // Whether the path of the property from the root, built with the path provider of the configuration, resolves back to
    // it as get_property resolves. A property for which no path is built cannot be resolved, so it fails closed.
    private static bool IsReadableByPath(McpServerConfiguration configuration, IInterceptorSubject root, RegisteredSubjectProperty property) =>
        root.TryGetRegisteredSubject() is { } registeredRoot &&
        property.TryGetPath(configuration.PathProvider, root) is { } path &&
        configuration.TryGetReadableProperty(registeredRoot, path) is { Index: null } resolved &&
        ReferenceEquals(resolved.Property, property);
}
