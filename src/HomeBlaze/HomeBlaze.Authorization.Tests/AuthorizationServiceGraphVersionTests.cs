using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class AuthorizationServiceGraphVersionTests : IDisposable
{
    private readonly AuthorizationService _service;
    private readonly TestRoot _root;

    public AuthorizationServiceGraphVersionTests()
    {
        var context = TestContext.Create();
        _service = new AuthorizationService(context, () => _root);
        _root = new TestRoot(context);
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public void WhenASubjectIsAttached_ThenTheGraphVersionChanges()
    {
        // Arrange
        var before = _service.GraphVersion;

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = new TagTestSubject() };

        // Assert
        Assert.NotEqual(before, _service.GraphVersion);
    }

    [Fact]
    public void WhenAKeptSubjectMovesToAnotherKey_ThenTheGraphVersionChanges()
    {
        // Arrange
        var device = new TagTestSubject();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var registered = device.TryGetRegisteredSubject();
        var before = _service.GraphVersion;

        // Act
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Renamed"] = device };

        // Assert
        Assert.Same(registered, device.TryGetRegisteredSubject());
        Assert.NotEqual(before, _service.GraphVersion);
    }

    [Fact]
    public void WhenAPropertyIsAddedAtRunTime_ThenTheGraphVersionChanges()
    {
        // Arrange
        var device = new TagTestSubject();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var before = _service.GraphVersion;

        // Act
        device.TryGetRegisteredSubject()!.AddProperty<string>("Added", _ => "value");

        // Assert
        Assert.NotEqual(before, _service.GraphVersion);
    }

    [Fact]
    public void WhenMetadataChanges_ThenTheGraphVersionChangesButNotForAnotherValue()
    {
        // Arrange
        var device = new TagTestSubject();
        _root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var value = new System.Runtime.CompilerServices.StrongBox<string?>(null);
        var metadata = device.TryGetRegisteredSubject()!.TryGetProperty(nameof(TagTestSubject.Temperature))!
            .AddAttribute(KnownAttributes.Metadata, typeof(string), _ => value.Value, null);
        var beforeValue = _service.GraphVersion;

        // Act
        device.Temperature = 21;
        var afterValue = _service.GraphVersion;
        metadata.Reference.SetPropertyValueWithInterception("{}", null, (_, newValue) => value.Value = (string?)newValue);

        // Assert
        Assert.Equal(beforeValue, afterValue);
        Assert.NotEqual(afterValue, _service.GraphVersion);
    }

    [Fact]
    public void WhenThePathsVersionChanges_ThenTheGraphVersionChangedBeforeIt()
    {
        // Arrange: the resolver is in the context before the service, as in the application.
        var context = TestContext.Create();
        TestRoot? root = null;
        var resolver = new SubjectPathResolver(context, () => root);
        context.AddService<ISubjectPathResolver>(resolver);
        using var service = new AuthorizationService(context, () => root);
        root = new TestRoot(context);
        var device = new TagTestSubject();

        // What a reader of the paths version would be answered, right when it is told that the version changed.
        var versions = new List<long>();
        var pathsVersion = new List<PropertyReference>();
        using (ReadPropertyRecorder.RecordOnCurrentThread(new RecordingTarget(pathsVersion)))
        {
            _ = resolver.PathsVersion;
        }

        using var subscription = Assert.Single(pathsVersion).SubscribeInline((in SubjectPropertyChange _) => versions.Add(service.GraphVersion));

        // Act: an attached subject, a moved one, a property added at run time and a detached subject.
        var beforeAttach = service.GraphVersion;
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = device };
        var atAttach = versions[^1];
        var beforeMove = service.GraphVersion;
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Renamed"] = device };
        var atMove = versions[^1];
        var beforeAdd = service.GraphVersion;
        device.TryGetRegisteredSubject()!.AddProperty<string>("Added", _ => "value");
        var atAdd = versions[^1];
        var beforeDetach = service.GraphVersion;
        root.Children = [];
        var atDetach = versions[^1];

        // Assert
        Assert.True(atAttach > beforeAttach);
        Assert.True(atMove > beforeMove);
        Assert.True(atAdd > beforeAdd);
        Assert.True(atDetach > beforeDetach);
    }

    private sealed class RecordingTarget(List<PropertyReference> reads) : IReadPropertyRecorderTarget
    {
        public void OnRead(PropertyReference property) => reads.Add(property);
    }
}
