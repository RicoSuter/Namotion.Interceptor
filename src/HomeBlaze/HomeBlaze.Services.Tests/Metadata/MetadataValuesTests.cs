using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Metadata;

public class MetadataValuesTests
{
    private static ImmutableDictionary<string, JsonElement> Parse(string json)
        => JsonElement.Parse(json).EnumerateObject().ToImmutableDictionary(property => property.Name, property => property.Value);

    [Fact]
    public void WhenTheSubjectAttachedAgainAfterItsRegistrationWasRead_ThenTheStaleRegistrationSetsNothingAndTheCurrentOneSets()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;
        store.Child = child;
        var current = Parse("""{ "navTitle": "Fan" }""");
        var stale = Parse("""{ "navTitle": "Pump" }""");
        var registration = child.TryGetRegisteredSubject()!;

        // Act
        MetadataValues.Set(registration, null, current);
        MetadataValues.Set(registration, nameof(MetadataTestSubject.Name), current);
        MetadataValues.Set(staleRegistration, null, stale);
        MetadataValues.Set(staleRegistration, nameof(MetadataTestSubject.Name), stale);

        // Assert
        Assert.NotSame(staleRegistration, registration);
        Assert.Same(current, child.GetMetadata());
        Assert.Same(current, registration.TryGetProperty(nameof(MetadataTestSubject.Name))!.GetMetadata());
    }

    [Fact]
    public void WhenTheSubjectAttachedAgainBeforeAnyValueWasSet_ThenTheStaleRegistrationAddsNothing()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;
        store.Child = child;

        // Act
        MetadataValues.Set(staleRegistration, null, Parse("""{ "navTitle": "Pump" }"""));

        // Assert
        Assert.Null(child.GetMetadata());
        Assert.Null(child.TryGetRegisteredSubject()!.TryGetProperty(KnownAttributes.Metadata));
    }

    [Fact]
    public void WhenTheSubjectIsNoLongerRegistered_ThenNothingIsSet()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;

        // Act
        MetadataValues.Set(staleRegistration, null, Parse("""{ "navTitle": "Pump" }"""));

        // Assert
        Assert.Null(staleRegistration.TryGetProperty(KnownAttributes.Metadata));
    }

    [Fact]
    public void WhenAFirstValueAddsTheMetadata_ThenItIsAddedUnderTheLockOfTheSubject()
    {
        // Arrange
        var handler = new LockRecordingHandler();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()
            .WithService<IPropertyLifecycleHandler>(() => handler, existing => ReferenceEquals(existing, handler));
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;

        // Act
        MetadataValues.Set(registration, null, Parse("""{ "navTitle": "Pump" }"""));
        MetadataValues.Set(registration, nameof(MetadataTestSubject.Name), Parse("""{ "comment": "outside" }"""));

        // Assert
        Assert.Equal([true, true], handler.AddedUnderLock);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(nameof(MetadataTestSubject.Name))]
    public void WhenTheMetadataMemberIsMissing_ThenItIsAddedWithoutMetadataAndALaterValueIsSetInIt(string? propertyName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var values = Parse("""{ "navTitle": "Pump" }""");

        // Act
        var member = MetadataValues.GetOrAddMember(registration, propertyName);
        var valueBefore = member?.GetValue();
        MetadataValues.Set(registration, propertyName, values);

        // Assert
        Assert.NotNull(member);
        Assert.True(member.IsMetadata());
        Assert.Null(valueBefore);
        Assert.Same(member, MetadataValues.GetOrAddMember(registration, propertyName));
        Assert.Same(values, member.GetValue());
    }

    [Fact]
    public void WhenTheMetadataMemberExists_ThenItIsReturnedWithItsValue()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var values = Parse("""{ "navTitle": "Pump" }""");
        MetadataValues.Set(registration, null, values);

        // Act
        var member = MetadataValues.GetOrAddMember(registration, null);

        // Assert
        Assert.Same(registration.TryGetProperty(KnownAttributes.Metadata), member);
        Assert.Same(values, child.GetMetadata());
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData(KnownAttributes.Metadata)]
    [InlineData(nameof(MetadataTestSubject.Name) + "@" + KnownAttributes.Metadata)]
    public void WhenThePropertyCannotHaveMetadata_ThenNoMemberIsAdded(string propertyName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        MetadataValues.GetOrAddMember(registration, null);
        MetadataValues.GetOrAddMember(registration, nameof(MetadataTestSubject.Name));
        var propertyCount = registration.Properties.Length;

        // Act
        var member = MetadataValues.GetOrAddMember(registration, propertyName);

        // Assert
        Assert.Null(member);
        Assert.Equal(propertyCount, registration.Properties.Length);
    }

    [Fact]
    public void WhenTheRegistrationIsStale_ThenNoMemberIsAdded()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        var store = new MetadataTestStore(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        store.Child = null;
        store.Child = child;

        // Act
        var member = MetadataValues.GetOrAddMember(staleRegistration, null);
        MetadataValues.Set(child.TryGetRegisteredSubject()!, null, Parse("""{ "navTitle": "Pump" }"""));

        // Assert
        Assert.Null(member);
        Assert.Null(staleRegistration.TryGetProperty(KnownAttributes.Metadata));
        Assert.Equal("Pump", child.GetMetadata()!["navTitle"].GetString());
    }

    [Theory]
    [InlineData(null, KnownAttributes.Metadata)]
    [InlineData(nameof(MetadataTestSubject.Name), nameof(MetadataTestSubject.Name) + "@" + KnownAttributes.Metadata)]
    public void WhenTheMemberToCheckIsMissing_ThenAStandInIsReturnedAndNothingIsAdded(string? propertyName, string memberName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var propertyCount = registration.Properties.Length;

        // Act
        var member = MetadataValues.GetMemberToCheck(registration, propertyName);

        // Assert
        Assert.NotNull(member);
        Assert.Equal(memberName, member.Name);
        Assert.True(member.IsMetadata());
        Assert.Same(registration, member.Parent);
        Assert.Equal(propertyCount, registration.Properties.Length);
        Assert.Null(registration.TryGetProperty(memberName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(nameof(MetadataTestSubject.Name))]
    public void WhenTheMemberToCheckExists_ThenItIsReturned(string? propertyName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var existing = MetadataValues.GetOrAddMember(registration, propertyName);

        // Act
        var member = MetadataValues.GetMemberToCheck(registration, propertyName);

        // Assert
        Assert.Same(existing, member);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData(KnownAttributes.Metadata)]
    [InlineData(nameof(MetadataTestSubject.Name) + "@" + KnownAttributes.Metadata)]
    public void WhenThePropertyCannotHaveMetadata_ThenThereIsNoMemberToCheck(string propertyName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTestSubject();
        _ = new MetadataTestStore(context) { Child = child };
        MetadataValues.GetOrAddMember(child.TryGetRegisteredSubject()!, nameof(MetadataTestSubject.Name));

        // Act
        var member = MetadataValues.GetMemberToCheck(child.TryGetRegisteredSubject()!, propertyName);

        // Assert
        Assert.Null(member);
    }

    private sealed class LockRecordingHandler : IPropertyLifecycleHandler
    {
        public List<bool> AddedUnderLock { get; } = [];

        public void AttachProperty(SubjectPropertyLifecycleChange change)
        {
            if (change.Property.Name == KnownAttributes.Metadata || change.Property.Name.EndsWith($"@{KnownAttributes.Metadata}", StringComparison.Ordinal))
            {
                AddedUnderLock.Add(Monitor.IsEntered(MetadataValues.GetLock(change.Subject)));
            }
        }

        public void DetachProperty(SubjectPropertyLifecycleChange change)
        {
        }
    }
}
