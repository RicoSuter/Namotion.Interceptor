using System.Collections.Immutable;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

/// <summary>A folder whose child order throws while <see cref="IsFailing"/> is set, which fails the whole build.</summary>
[InterceptorSubject]
public partial class NavigationTestFailingFolder : IMetadataContainer
{
    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public bool IsFailing { get; set; }

    public ImmutableArray<string> ChildOrder
        => IsFailing ? throw new InvalidOperationException("The child order cannot be read.") : [];

    public NavigationTestFailingFolder()
    {
        Children = new();
    }
}
