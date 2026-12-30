using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A value that is calculated on each read, for pages only.</summary>
[InterceptorSubject]
public partial class TestUnpublishedValue
{
    public object? Value => 5m;

    [Derived]
    [PropertyAttribute(nameof(Value), KnownAttributes.State)]
    public StateMetadata Value_State => new() { PublishesChanges = false };
}
