using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

/// <summary>A folder with a page in a property of its own, whose path an inlined child with the key <c>Page</c> has as well.</summary>
[InterceptorSubject]
public partial class NavigationTestAmbiguousFolder
{
    public partial NavigationTestPage? Page { get; set; }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public NavigationTestAmbiguousFolder()
    {
        Children = new();
    }
}
