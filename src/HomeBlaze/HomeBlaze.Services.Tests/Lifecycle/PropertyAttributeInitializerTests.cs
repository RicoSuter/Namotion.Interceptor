using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Lifecycle;

/// <summary>
/// Tests how <see cref="PropertyAttributeInitializer"/> shares the definitions of a type while other threads and handlers
/// add properties to a subject that attaches.
/// </summary>
public class PropertyAttributeInitializerTests
{
    [Fact]
    public void WhenTwoSubjectsOfATypeAttach_ThenTheyShareTheMetadata()
    {
        // Arrange
        var context = CreateContext();

        // Act
        var first = new InitializerTestSubject(context);
        var second = new InitializerTestSubject(context);

        // Assert
        var metadata = GetState(first, nameof(InitializerTestSubject.First));
        Assert.NotNull(metadata);
        Assert.Same(metadata, GetState(second, nameof(InitializerTestSubject.First)));
    }

    [Fact]
    public void WhenTheInitializerIsRegisteredBeforeTheOtherHandlers_ThenAChildGetsItsMetadata()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer())
            .WithFullPropertyTracking()
            .WithRegistry();
        var parent = new InitializerTestSubject(context);

        // Act
        parent.Child = new InitializerTestSubject();

        // Assert
        Assert.NotNull(GetState(parent, nameof(InitializerTestSubject.First)));
        Assert.NotNull(GetState(parent.Child, nameof(InitializerTestSubject.First)));
    }

    [Fact]
    public void WhenAnAttributeIsAddedWhileTheDefinitionsOfTheTypeAreCreated_ThenTheNextSubjectStillGetsAll()
    {
        // Arrange
        var context = CreateContext(new InterruptingHandler());
        var first = new InterruptedTestSubject
        {
            // As another thread would, between the read of the properties and the one of the last property's attributes.
            Interruption = subject =>
            {
                var registered = subject.TryGetRegisteredSubject()!;
                var last = registered.Properties.Last(property => property.ReflectionAttributes.OfType<StateAttribute>().Any());
                last.AddAttribute(KnownAttributes.State, typeof(StateMetadata), _ => new StateMetadata(), null);
            }
        };

        // Act
        ((IInterceptorSubject)first).Context.AddFallbackContext(context);
        var second = new InterruptedTestSubject();
        ((IInterceptorSubject)second).Context.AddFallbackContext(context);

        // Assert
        Assert.Null(first.Interruption);
        Assert.NotNull(GetState(second, nameof(InterruptedTestSubject.First)));
        Assert.NotNull(GetState(second, nameof(InterruptedTestSubject.Second)));
    }

    [Fact]
    public async Task WhenAnotherThreadAddsAStatePropertyDuringTheAttach_ThenOnlyThatThreadAddsItsMetadata()
    {
        // Arrange
        var handler = new ConcurrentAddHandler();
        var context = CreateContext(handler);

        // Act
        var subject = new InitializerTestSubject(context);

        // Assert
        var added = subject.TryGetRegisteredSubject()!.TryGetProperty(ConcurrentAddHandler.PropertyName)!;
        var isAddedByTheAttach = added.TryGetAttribute(KnownAttributes.State) is not null;
        handler.Continue.SetResult();
        await handler.AddTask!.WaitAsync(TestTimeouts.Default);
        Assert.False(isAddedByTheAttach);
        Assert.Equal("Added", GetState(subject, ConcurrentAddHandler.PropertyName)?.Title);
        Assert.NotNull(GetState(subject, nameof(InitializerTestSubject.First)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WhenAPropertyHasTwoConfigurationAttributesAndOneIsSecret_ThenItIsSecretAndNoState(bool isFirstSecret, bool isSecondSecret)
    {
        // Arrange
        var registered = new InitializerTestSubject(CreateContext()).TryGetRegisteredSubject()!;

        // Act
        var property = registered.AddProperty(
            "Key", typeof(string), _ => null, null,
            new StateAttribute(),
            new ConfigurationAttribute { IsSecret = isFirstSecret },
            new ConfigurationAttribute { IsSecret = isSecondSecret });

        // Assert
        var metadata = property.TryGetAttribute(KnownAttributes.Configuration)?.GetValue() as ConfigurationMetadata;
        Assert.True(metadata?.IsSecret);
        Assert.Null(property.TryGetAttribute(KnownAttributes.State));
    }

    private static StateMetadata? GetState(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!.TryGetAttribute(KnownAttributes.State)?.GetValue() as StateMetadata;

    private static IInterceptorSubjectContext CreateContext(object? handler = null)
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        if (handler is not null)
        {
            context.AddService(handler);
        }

        return context.WithService<IPropertyLifecycleHandler>(
            () => new PropertyAttributeInitializer(),
            service => service is PropertyAttributeInitializer);
    }

    /// <summary>Lets the next reads of the properties of an <see cref="InterruptedTestSubject"/> run its interruption.</summary>
    [RunsAfter(typeof(SubjectRegistry)), RunsBefore(typeof(PropertyAttributeInitializer))]
    private sealed class InterruptingHandler : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change is { IsContextAttach: true, Subject: InterruptedTestSubject subject })
            {
                subject.IsAttaching = true;
            }
        }
    }

    /// <summary>
    /// Adds a property on another thread before the attributes of an attaching subject are added, and holds that thread
    /// between the registration of the property and its attach.
    /// </summary>
    [RunsAfter(typeof(SubjectRegistry)), RunsBefore(typeof(PropertyAttributeInitializer))]
    private sealed class ConcurrentAddHandler : ILifecycleHandler, IPropertyLifecycleHandler
    {
        public const string PropertyName = "Extra";

        private readonly TaskCompletionSource _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task? AddTask { get; private set; }

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && AddTask is null)
            {
                var registered = change.Subject.TryGetRegisteredSubject()!;
                AddTask = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
                {
                    registered.AddProperty(PropertyName, typeof(string), _ => null, null, new StateAttribute { Title = "Added" });
                });
                Assert.True(_registered.Task.Wait(TestTimeouts.Default));
            }
        }

        public void AttachProperty(SubjectPropertyLifecycleChange change)
        {
            if (change.Property.Name == PropertyName)
            {
                _registered.SetResult();
                Assert.True(Continue.Task.Wait(TestTimeouts.Default));
            }
        }

        public void DetachProperty(SubjectPropertyLifecycleChange change)
        {
        }
    }
}

[InterceptorSubject]
public partial class InitializerTestSubject
{
    [State]
    public partial string? First { get; set; }

    public partial InitializerTestSubject? Child { get; set; }
}

[InterceptorSubject]
public partial class InterruptedTestSubjectBase
{
    [State]
    public partial string? First { get; set; }

    [State]
    public partial string? Second { get; set; }
}

/// <summary>
/// Runs <see cref="Interruption"/> once, at the second read of its properties after <see cref="IsAttaching"/> is set. The
/// initializer reads them first as the key of the shared definitions and then for each property that it defines attributes
/// for, so the second read is the first one between the key and the definitions.
/// </summary>
public class InterruptedTestSubject : InterruptedTestSubjectBase, IInterceptorSubject
{
    private int _reads;

    public bool IsAttaching { get; set; }

    public Action<IInterceptorSubject>? Interruption { get; set; }

    IReadOnlyDictionary<string, SubjectPropertyMetadata> IInterceptorSubject.Properties
    {
        get
        {
            if (IsAttaching && ++_reads == 2 && Interruption is { } interruption)
            {
                Interruption = null;
                interruption(this);
            }

            return GetInstanceProperties() ?? DefaultProperties;
        }
    }
}
