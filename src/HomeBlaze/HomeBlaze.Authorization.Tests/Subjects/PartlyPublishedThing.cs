using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>A subject with a state that publishes its changes and one that does not.</summary>
[InterceptorSubject]
public partial class PartlyPublishedThing
{
    public decimal Published => 1m;

    [Derived]
    [PropertyAttribute(nameof(Published), KnownAttributes.State)]
    public StateMetadata Published_State => new();

    public object? Unpublished => 2m;

    [Derived]
    [PropertyAttribute(nameof(Unpublished), KnownAttributes.State)]
    public StateMetadata Unpublished_State => new() { PublishesChanges = false };
}
