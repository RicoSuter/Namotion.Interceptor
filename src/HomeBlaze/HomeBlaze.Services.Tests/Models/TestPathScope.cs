using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Models;

[InterceptorSubject]
public partial class TestPathScopeHost
{
    public partial TestPathScope? Scope { get; set; }

    public partial TestPathScope? OtherScope { get; set; }

    public partial TestContainer? Device { get; set; }
}

/// <summary>A path scope that knows its <see cref="Block"/> by the name "block".</summary>
[InterceptorSubject]
public partial class TestPathScope : IPathScope
{
    public partial TestContainer? Block { get; set; }

    public IInterceptorSubject? TryGetNamedSubject(string name) => name == "block" ? Block : null;
}
