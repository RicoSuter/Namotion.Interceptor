using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Models;

/// <summary>A scope that knows its <see cref="Block"/> as <c>block</c> and <see cref="Unlinked"/> as <c>unlinked</c>.</summary>
[InterceptorSubject]
public partial class TestPathScope : IPathScope
{
    public partial TestContainer? Block { get; set; }

    /// <summary>Gets or sets a subject the scope names without holding it, as a page names a block before it is attached.</summary>
    public TestContainer? Unlinked { get; set; }

    public IInterceptorSubject? TryGetNamedSubject(string name) => name switch
    {
        "block" => Block,
        "unlinked" => Unlinked,
        _ => null
    };
}

/// <summary>A root that holds a scope and, beside it, a subject outside of the scope.</summary>
[InterceptorSubject]
public partial class TestPathScopeRoot
{
    public partial TestContainer? Outside { get; set; }

    public partial TestPathScope? Scope { get; set; }
}

/// <summary>A root that holds a scope, possibly twice, and a device beside it.</summary>
[InterceptorSubject]
public partial class TestPathScopeHost
{
    public partial TestPathScope? Scope { get; set; }

    public partial TestPathScope? OtherScope { get; set; }

    public partial TestContainer? Device { get; set; }
}
