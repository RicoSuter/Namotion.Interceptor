using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using HomeBlaze.Authorization;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

public sealed class CalculatedValueAccessTests : IDisposable
{
    private const string Email = "alice@example.com";

    private readonly IInterceptorSubjectContext _context;
    private readonly TestFolder _root;
    private readonly SubjectPathResolver _resolver;
    private readonly AuthorizationService _authorization;

    // While it is false, path resolution and authorization have no root, and every policy denies everything.
    private bool _isRootLoaded = true;

    public CalculatedValueAccessTests()
    {
        _context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents().WithLifecycle();
        _root = new TestFolder(_context) { Children = [], Label = "7" };
        _resolver = new SubjectPathResolver(_context, () => _isRootLoaded ? _root : null);
        _context.AddService(_resolver);
        _authorization = new AuthorizationService(_context, () => _isRootLoaded ? _root : null);
    }

    public void Dispose() => _authorization.Dispose();

    private CalculatedValue Calculate(string expression) => new(_resolver, _authorization) { Expression = expression };

    private void Add(string name, IInterceptorSubject subject) =>
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { [name] = subject };

    [Fact]
    public void WhenTheExpressionReadsTheEmailOfAUser_ThenTheValueIsMissingAlsoThroughAnotherCalculatedValue()
    {
        // Arrange
        var alice = new User();
        Add("Alice", alice);
        var email = alice.TryGetRegisteredSubject()!.TryGetProperty(nameof(User.Email))!;
        email.SetValue(Email);
        var direct = Calculate("/Alice/Email");
        var nested = Calculate("/Direct/Value");
        var isKnown = Calculate("(/Alice/Email ?? 'none') == 'none'");

        // Act
        Add("Direct", direct);
        Add("Nested", nested);
        Add("IsKnown", isKnown);

        // Assert
        Assert.Equal(Email, email.GetValue());
        Assert.Null(direct.Value);
        Assert.Null(nested.Value);
        Assert.Equal(true, isKnown.Value);
    }

    [Theory]
    [InlineData("/Device/Speed")]
    [InlineData("/Nested/Value")]
    [InlineData("/Label")]
    public async Task WhenPoliciesBecomeAvailable_ThenTheNextStructureChangePublishesTheValue(string path)
    {
        // Arrange: the reader still has the policies from before the root when the path is first resolved with the root
        _isRootLoaded = false;
        var published = new ConcurrentDictionary<IInterceptorSubject, object?>();
        using var subscription = _context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            if (change.Property.Name == nameof(CalculatedValue.Value))
            {
                published[change.Property.Subject] = change.GetNewValue<object?>();
            }
        });
        var elsewhere = new TestFolder { Children = [] };
        var value = Calculate(path);
        Add("Elsewhere", elsewhere);
        Add("Device", new TestDevice { Speed = 7 });
        Add("Nested", Calculate("/Device/Speed"));
        Add("Value", value);
        Assert.False(UnattendedReadPermissions.For(_authorization).CanRead(_root.TryGetRegisteredSubject()!));
        Assert.Null(value.Value);
        var policiesChanged = new TaskCompletionSource();
        _authorization.PoliciesChanged += () => policiesChanged.TrySetResult();
        _isRootLoaded = true;
        elsewhere.Children = new Dictionary<string, IInterceptorSubject> { ["First"] = new TestDevice() };
        _authorization.GetRoleNames();
        await policiesChanged.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        elsewhere.Children = [];

        // Assert: a read calculates the value again, so only what was published shows a value that was missed
        Assert.Equal(7, Convert.ToInt32(published.GetValueOrDefault(value)));
    }
}
