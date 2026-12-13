using System.Reactive.Concurrency;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Recorder;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// A dynamic derived getter and setter run without their subject's lock, like a generated derived getter and setter,
/// while they still pass the interceptors. A dynamic property with backing data keeps reading and writing under the lock.
/// </summary>
public class DynamicPropertyLockTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenDynamicDerivedPropertyIsRead_ThenItsGetterRunsWithoutTheSubjectLock(bool hasReadInterceptor)
    {
        // Arrange
        var registered = new Person(CreateContext(hasReadInterceptor)).TryGetRegisteredSubject()!;
        var property = registered.AddDerivedProperty("IsLocked", typeof(bool), IsSubjectLocked);

        // Act
        var isLocked = property.GetValue();

        // Assert
        Assert.False((bool)isLocked!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenDynamicDerivedAttributeIsRead_ThenItsGetterRunsWithoutTheSubjectLock(bool hasReadInterceptor)
    {
        // Arrange
        var registered = new Person(CreateContext(hasReadInterceptor)).TryGetRegisteredSubject()!;
        var attribute = registered.TryGetProperty(nameof(Person.FirstName))!
            .AddDerivedAttribute("IsLocked", typeof(bool), IsSubjectLocked, null);

        // Act
        var isLocked = attribute.GetValue();

        // Assert
        Assert.False((bool)isLocked!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenDynamicPropertyWithBackingDataIsRead_ThenItsGetterRunsUnderTheSubjectLock(bool hasReadInterceptor)
    {
        // Arrange
        var registered = new Person(CreateContext(hasReadInterceptor)).TryGetRegisteredSubject()!;
        var property = registered.AddProperty("IsLocked", typeof(bool), IsSubjectLocked, null);

        // Act
        var isLocked = property.GetValue();

        // Assert
        Assert.True((bool)isLocked!);
    }

    [Fact]
    public void WhenDynamicDerivedPropertyIsWritten_ThenItsSetterRunsWithoutTheSubjectLockAndTheWriteIsPublished()
    {
        // Arrange
        var context = CreateContext(hasReadInterceptor: false);
        var person = new Person(context);
        bool? isLocked = null;
        var property = person.TryGetRegisteredSubject()!.AddDerivedProperty("Name", typeof(string),
            subject => ((Person)subject).FirstName,
            (subject, value) =>
            {
                isLocked = Monitor.IsEntered(subject.SyncRoot);
                ((Person)subject).FirstName = (string?)value;
            });

        var changes = new List<SubjectPropertyChange>();
        using var subscription = context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);

        // Act
        property.SetValue("A");

        // Assert
        Assert.False(isLocked);
        Assert.Equal("A", person.FirstName);
        Assert.Equal("A", property.GetValue());
        Assert.Contains(changes, change => change.Property == property.Reference && change.GetNewValue<string?>() == "A");
        Assert.True(property.Reference.TryGetWriteState(includeSourceCommitsInRevision: true, out var revision, out _));
        Assert.True(revision > 0);
    }

    [Fact]
    public void WhenDynamicPropertyWithBackingDataIsWritten_ThenItsSetterRunsUnderTheSubjectLock()
    {
        // Arrange
        var registered = new Person(CreateContext(hasReadInterceptor: false)).TryGetRegisteredSubject()!;
        bool? isLocked = null;
        var property = registered.AddProperty("Data", typeof(int),
            _ => 0,
            (subject, _) => isLocked = Monitor.IsEntered(subject.SyncRoot));

        // Act
        property.SetValue(1);

        // Assert
        Assert.True(isLocked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenDynamicDerivedGetterOrSetterThrows_ThenTheOriginalExceptionPropagates(bool isWrite)
    {
        // Arrange
        var person = new Person(CreateContext(hasReadInterceptor: true));
        var shouldThrow = false;
        var property = person.TryGetRegisteredSubject()!.AddDerivedProperty("Failing", typeof(string),
            _ => shouldThrow ? throw new InvalidOperationException("getter") : "A",
            (_, _) => throw new InvalidOperationException("setter"));
        shouldThrow = !isWrite;

        // Act & Assert
        // A missing re-enter of the lock would surface as SynchronizationLockException from the terminal's lock exit.
        var exception = Assert.Throws<InvalidOperationException>(() =>
        {
            if (isWrite)
            {
                property.SetValue("B");
            }
            else
            {
                property.GetValue();
            }
        });
        Assert.Equal(isWrite ? "setter" : "getter", exception.Message);
    }

    [Fact]
    public void WhenDynamicDerivedPropertyIsReadInARecorderScope_ThenTheReadIsRecorded()
    {
        // Arrange
        var person = new Person(CreateContext(hasReadInterceptor: true)) { FirstName = "A" };
        var property = person.TryGetRegisteredSubject()!
            .AddDerivedProperty("Greeting", typeof(string), subject => "Hello " + ((Person)subject).FirstName);

        // Act
        ICollection<PropertyReference> properties;
        using (var scope = ReadPropertyRecorder.Start())
        {
            Assert.Equal("Hello A", property.GetValue());
            properties = scope.GetPropertiesAndDispose();
        }

        // Assert
        Assert.Contains(property.Reference, properties);
        Assert.Contains(new PropertyReference(person, nameof(Person.FirstName)), properties);
    }

    private static object? IsSubjectLocked(IInterceptorSubject subject) => Monitor.IsEntered(subject.SyncRoot);

    // The read recorder puts an interceptor in the read chain, so that its terminal is the one that runs.
    private static IInterceptorSubjectContext CreateContext(bool hasReadInterceptor)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        return hasReadInterceptor ? context.WithReadPropertyRecorder() : context;
    }
}
