using System.Collections.Immutable;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A container with an order of its children, as storage folders have.</summary>
[InterceptorSubject]
public partial class TestOrderedFolder : IMetadataContainer
{
    public TestOrderedFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    [State]
    public partial ImmutableArray<string> ChildOrder { get; set; }
}
