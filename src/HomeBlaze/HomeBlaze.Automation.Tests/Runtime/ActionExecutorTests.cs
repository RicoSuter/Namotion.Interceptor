using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Automation.Runtime;
using HomeBlaze.Automation.Tests.Testing;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Automation.Tests.Runtime;

public sealed class ActionExecutorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

    private readonly RuleGraph _graph = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly AuthorizationService _authorization;

    // Over the graph of the test, so that the permissions an operation gets see its subjects as visible.
    public ActionExecutorTests() => _authorization = TestAuthorization.CreateService(_graph.Graph);

    public void Dispose() => _authorization.Dispose();

    private ActionExecutor CreateExecutor() => new(_graph.Resolver, _authorization, serviceProvider: null, _time);

    private ActionScope CreateScope(IReadOnlyList<string>? roles = null) =>
        new(_graph.Host, _graph.Rule, new AutomationEvaluation(_graph.Resolver, _graph.Rule, Now, TimeZoneInfo.Utc, FixedPermissions.Unrestricted), AllowsEvent: false, Roles: roles ?? TestAuthorization.Operator);

    private static InvokeOperationAction Invoke(string path, Dictionary<string, string>? arguments = null) =>
        new() { OperationPath = path, Arguments = arguments ?? new Dictionary<string, string>() };

    [Fact]
    public async Task WhenAnOperationIsInvoked_ThenItRunsWithItsBoundArguments()
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var result = await executor.InvokeOperationAsync(Invoke("/Blinds/MoveTo", new() { ["position"] = "40" }), CreateScope(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("/Blinds/MoveTo(position: 40)", result.Message);
        Assert.Equal(40, _graph.Blinds.Position);
    }

    [Fact]
    public async Task WhenANotificationIsSent_ThenItsRecordIsBoundPerMember()
    {
        // Arrange
        var executor = CreateExecutor();
        var action = Invoke("/Notifier/SendNotification", new() { ["notification.Message"] = "Gust {{ /Weather/Gust | raw }} m/s" });

        // Act
        var result = await executor.InvokeOperationAsync(action, CreateScope(), CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("Gust 9 m/s", Assert.Single(_graph.Notifier.Sent).Message);
    }

    [Theory]
    [InlineData("/Blinds/Calibrate", "/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation")]
    [InlineData("/Blinds/Teach", "/Blinds/Teach can only be completed by a person at a user interface and cannot be called by an automation")]
    [InlineData("/Blinds/GetPosition", "/Blinds/GetPosition is a query, not an operation")]
    [InlineData("/Blinds/Nothing", "No operation at /Blinds/Nothing")]
    [InlineData("/Blinds/Jam", "/Blinds/Jam() failed: The motor is jammed.")]
    public async Task WhenAnOperationCannotRun_ThenTheResultIsAFailureWithTheReason(string path, string expected)
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var result = await executor.InvokeOperationAsync(Invoke(path), CreateScope(), CancellationToken.None);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Message);
    }

    [Fact]
    public async Task WhenAnOperationIsDisabled_ThenItIsRefused()
    {
        // Arrange
        var executor = CreateExecutor();
        _graph.Blinds.IsLocked = true;

        // Act
        var result = await executor.InvokeOperationAsync(Invoke("/Blinds/Open"), CreateScope(), CancellationToken.None);

        // Assert
        Assert.Equal("/Blinds/Open is disabled", result.Message);
        Assert.Equal(0, _graph.Blinds.OpenCount);
    }

    [Fact]
    public async Task WhenAnOperationTakesThePermissionsOfItsCaller_ThenItGetsThoseOfTheRolesOfTheAutomation()
    {
        // Arrange
        var executor = CreateExecutor();
        var blinds = _graph.Blinds.TryGetRegisteredSubject()!;
        var position = blinds.TryGetProperty(nameof(TestBlinds.Position))!;
        var open = blinds.TryGetProperty(nameof(TestBlinds.Open))!;
        var label = blinds.TryGetProperty(nameof(TestBlinds.Label))!;

        // Act
        var withReader = await executor.InvokeOperationAsync(Invoke("/Blinds/Inspect"), CreateScope([BuiltInRoles.OperatorName, BuiltInRoles.ReaderName]), CancellationToken.None);
        var withReaderPermissions = _graph.Blinds.InspectedPermissions;
        var custom = await executor.InvokeOperationAsync(Invoke("/Blinds/Inspect"), CreateScope([BuiltInRoles.OperatorName]), CancellationToken.None);
        var operatorPermissions = _graph.Blinds.InspectedPermissions;

        // Assert
        Assert.True(withReader.IsSuccess, withReader.Message);
        Assert.True(custom.IsSuccess, custom.Message);
        Assert.IsType<PrincipalPermissions>(withReaderPermissions);
        Assert.NotSame(withReaderPermissions, operatorPermissions);
        Assert.NotNull(operatorPermissions);
        Assert.True(operatorPermissions.CanWrite(position));
        Assert.True(operatorPermissions.CanInvoke(open));
        Assert.False(operatorPermissions.CanWrite(label));
        Assert.False(operatorPermissions.CanAdminister(position));
    }

    [Fact]
    public async Task WhenTheRolesAndTheirDefinitionsStayTheSame_ThenTheNextActionReusesThePermissions()
    {
        // Arrange
        var executor = CreateExecutor();
        TestAuthorization.AddRoles(_graph.Graph, new AuthorizationRole { Name = TestAuthorization.StormBlinds, Includes = [BuiltInRoles.OperatorName] });
        var scope = CreateScope([TestAuthorization.StormBlinds]);

        // Act
        await executor.InvokeOperationAsync(Invoke("/Blinds/Inspect"), scope, CancellationToken.None);
        var first = _graph.Blinds.InspectedPermissions;
        await executor.InvokeOperationAsync(Invoke("/Blinds/Inspect"), scope, CancellationToken.None);
        var second = _graph.Blinds.InspectedPermissions;
        TestAuthorization.AddRoles(_graph.Graph, TestAuthorization.DenyOpen());
        await executor.InvokeOperationAsync(Invoke("/Blinds/Inspect"), scope, CancellationToken.None);
        var afterChange = _graph.Blinds.InspectedPermissions;
        var open = await executor.InvokeOperationAsync(Invoke("/Blinds/Open"), scope, CancellationToken.None);

        // Assert
        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.NotSame(first, afterChange);
        Assert.Equal("/Blinds/Open: the role 'storm-blinds' denies calling it", open.Message);
        Assert.Equal(0, _graph.Blinds.OpenCount);
    }

    [Fact]
    public async Task WhenTheRolesDeny_ThenNothingRunsAndTheRefusalStartsWithThePath()
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var call = await executor.InvokeOperationAsync(Invoke("/Blinds/Close"), CreateScope([BuiltInRoles.ReaderName]), CancellationToken.None);
        var write = executor.SetProperty(new SetPropertyAction { PropertyPath = "/Blinds/Position", Value = "5" }, CreateScope([BuiltInRoles.ReaderName]));

        // Assert
        Assert.Equal("/Blinds/Close: no role of the automation allows calling it", call.Message);
        Assert.Equal("/Blinds/Position: no role of the automation allows writing it", write.Message);
        Assert.Equal(0, _graph.Blinds.CloseCount);
        Assert.Equal(0, _graph.Blinds.Position);
    }

    [Fact]
    public async Task WhenAnOperationRequiresConfirmationOrIsDisabled_ThenThatIsTheRefusalAlthoughTheRolesCannotBeUsed()
    {
        // Arrange
        var executor = CreateExecutor();
        _graph.Blinds.IsLocked = true;

        // Act
        var confirmation = await executor.InvokeOperationAsync(Invoke("/Blinds/Calibrate"), CreateScope([]), CancellationToken.None);
        var disabled = await executor.InvokeOperationAsync(Invoke("/Blinds/Open"), CreateScope([]), CancellationToken.None);

        // Assert
        Assert.Equal("/Blinds/Calibrate requires confirmation by a person and cannot be called by an automation", confirmation.Message);
        Assert.Equal("/Blinds/Open is disabled", disabled.Message);
    }

    [Fact]
    public async Task WhenTheRolesCannotBeUsed_ThenEveryCallAndWriteIsRefusedWithTheReason()
    {
        // Arrange
        const string reason = "the roles of the automation cannot be used";
        var executor = CreateExecutor();
        var write = new SetPropertyAction { PropertyPath = "/Blinds/Position", Value = "5" };

        // Act
        var call = await executor.InvokeOperationAsync(Invoke("/Blinds/Close"), CreateScope([]), CancellationToken.None);
        var written = executor.SetProperty(write, CreateScope([]));
        var described = executor.Describe(write, CreateScope([]));

        // Assert
        Assert.StartsWith($"/Blinds/Close: {reason}", call.Message);
        Assert.StartsWith($"/Blinds/Position: {reason}", written.Message);
        Assert.StartsWith($"/Blinds/Position: {reason}", described);
        Assert.Equal(0, _graph.Blinds.CloseCount);
        Assert.Equal(0, _graph.Blinds.Position);
    }

    [Fact]
    public async Task WhenAnOperationDoesNotEnd_ThenItTimesOutAfterOneMinute()
    {
        // Arrange
        var executor = CreateExecutor();
        var call = executor.InvokeOperationAsync(Invoke("/Blinds/Hang"), CreateScope(), CancellationToken.None);

        // Act
        _time.Advance(ActionExecutor.Timeout);
        var result = await call;

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal("/Blinds/Hang() timed out after 60 seconds", result.Message);
    }

    [Fact]
    public void WhenAPropertyIsWritten_ThenTheValueIsConvertedAndSet()
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var result = executor.SetProperty(new SetPropertyAction { PropertyPath = "/Blinds/Position", Value = "/Weather/Gust * 2" }, CreateScope());

        // Assert
        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("/Blinds/Position = 18", result.Message);
        Assert.Equal(18, _graph.Blinds.Position);
    }

    [Fact]
    public void WhenANullablePropertyIsWrittenWithAnEmptyValue_ThenItIsCleared()
    {
        // Arrange
        var executor = CreateExecutor();
        _graph.Blinds.Tilt = 0.5;

        // Act
        var result = executor.SetProperty(new SetPropertyAction { PropertyPath = "/Blinds/Tilt", Value = "" }, CreateScope());

        // Assert
        Assert.True(result.IsSuccess, result.Message);
        Assert.Null(_graph.Blinds.Tilt);
    }

    [Fact]
    public void WhenANullableReferencePropertyIsWrittenWithAnEmptyValue_ThenItIsCleared()
    {
        // Arrange
        var executor = CreateExecutor();
        _graph.Blinds.LastPresets = [1];

        // Act
        var result = executor.SetProperty(new SetPropertyAction { PropertyPath = "/Blinds/LastPresets", Value = "" }, CreateScope());

        // Assert
        Assert.True(result.IsSuccess, result.Message);
        Assert.Null(_graph.Blinds.LastPresets);
    }

    [Fact]
    public void WhenANonNullableReferencePropertyIsWrittenWithAnEmptyValue_ThenTheWriteFailsAndKeepsTheValue()
    {
        // Arrange
        var executor = CreateExecutor();
        _graph.Blinds.Presets = [1];

        // Act
        var result = executor.SetProperty(new SetPropertyAction { PropertyPath = "/Blinds/Presets", Value = "" }, CreateScope());

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal([1], _graph.Blinds.Presets);
    }

    [Theory]
    [InlineData("/Blinds/Level", "/Blinds/Level is read-only")]
    [InlineData("/Blinds/Label", "/Blinds/Label is configuration, which an automation cannot change")]
    [InlineData("/Blinds/Close", "/Blinds/Close is an operation; call it with an operation action")]
    [InlineData("/Host/Rules[r1]/LastTriggeredAt", "/Host/Rules[r1]/LastTriggeredAt is read-only")]
    [InlineData("/Blinds/Nothing", "No property at /Blinds/Nothing")]
    public void WhenAPropertyCannotBeWritten_ThenTheWriteIsRefused(string path, string expected)
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var result = executor.SetProperty(new SetPropertyAction { PropertyPath = path, Value = "1" }, CreateScope());

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Message);
    }

    [Fact]
    public void WhenAnActionIsDescribed_ThenNothingRuns()
    {
        // Arrange
        var executor = CreateExecutor();

        // Act
        var call = executor.Describe(Invoke("/Blinds/MoveTo", new() { ["position"] = "/Weather/Gust" }), CreateScope());
        var write = executor.Describe(new SetPropertyAction { PropertyPath = "/Blinds/Position", Value = "3" }, CreateScope());

        // Assert
        Assert.Equal("/Blinds/MoveTo(position: 9)", call);
        Assert.Equal("/Blinds/Position = 3", write);
        Assert.Equal(0, _graph.Blinds.Position);
    }
}
