using Bunit;
using HomeBlaze.Authorization;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

public sealed class CalculatedValueAccessTests : WidgetAccessTestBase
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
        _context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents().WithLifecycle().WithReadPropertyRecorder();
        _root = new TestFolder(_context) { Children = [], Label = "7" };
        _resolver = new SubjectPathResolver(_context, () => _isRootLoaded ? _root : null);
        _context.AddService(_resolver);
        _authorization = new AuthorizationService(_context, () => _isRootLoaded ? _root : null);
    }

    protected override ValueTask DisposeFixturesAsync()
    {
        _authorization.Dispose();
        return ValueTask.CompletedTask;
    }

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
    public async Task WhenPoliciesBecomeAvailable_ThenAPageShowsTheValueAfterTheNextStructureChange(string path)
    {
        // Arrange: the reader still has the policies from before the root when the path is first resolved with the root
        _isRootLoaded = false;
        var elsewhere = new TestFolder { Children = [] };
        var value = Calculate(path);
        Add("Elsewhere", elsewhere);
        Add("Device", new TestDevice { Speed = 7 });
        Add("Nested", Calculate("/Device/Speed"));
        Add("Value", value);
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var page = Render<ValueText>(parameters => parameters.Add(text => text.Value, value));
        Assert.False(UnattendedReadPermissions.For(_authorization).CanRead(_root.TryGetRegisteredSubject()!));
        Assert.Equal(string.Empty, page.Markup);
        var policiesChanged = new TaskCompletionSource();
        _authorization.PoliciesChanged += () => policiesChanged.TrySetResult();
        _isRootLoaded = true;
        elsewhere.Children = new Dictionary<string, IInterceptorSubject> { ["First"] = new TestDevice() };
        _authorization.GetRoleNames();
        await policiesChanged.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        elsewhere.Children = [];

        // Assert
        page.WaitForAssertion(() => Assert.Equal("7", page.Markup), TimeSpan.FromSeconds(10));
    }

    private sealed class ValueText : ComponentBase
    {
        [Parameter]
        public required CalculatedValue Value { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Value.Value);
    }
}
