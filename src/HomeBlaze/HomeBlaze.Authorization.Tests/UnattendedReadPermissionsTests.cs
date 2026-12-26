using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public sealed class UnattendedReadPermissionsTests : IDisposable
{
    private readonly AuthorizationService _service;
    private readonly TestRoot _root;
    private readonly TagTestSubject _device = new();
    private bool _isRootAvailable;

    public UnattendedReadPermissionsTests()
    {
        var context = TestContext.Create();
        _service = new AuthorizationService(context, () => _isRootAvailable ? _root : null);
        _root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Device"] = _device }
        };
    }

    public void Dispose() => _service.Dispose();

    [Fact]
    public async Task WhenThePoliciesChange_ThenTheSharedReaderFollowsThem()
    {
        // Arrange
        var member = _device.TryGetRegisteredSubject()!.TryGetProperty(nameof(TagTestSubject.Plain))!;
        var permissions = UnattendedReadPermissions.For(_service);
        var raised = 0;
        _service.PoliciesChanged += () => Interlocked.Increment(ref raised);
        var deniedBefore = !permissions.CanRead(member);

        // Act
        _isRootAvailable = true;
        _ = _service.GetSnapshot();
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref raised) > 0, message: "PoliciesChanged should be raised.");

        // Assert
        Assert.True(deniedBefore);
        Assert.True(permissions.CanRead(member));
        Assert.Same(permissions, UnattendedReadPermissions.For(_service));
    }
}
