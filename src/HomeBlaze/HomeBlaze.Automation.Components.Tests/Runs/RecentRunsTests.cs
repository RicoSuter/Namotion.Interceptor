using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Components.Runs;
using HomeBlaze.Automation.Components.Tests.Testing;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Automation.Components.Tests.Runs;

public class RecentRunsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

    // The run properties are set by the runtime only, so a test sets them through the property metadata of the subject.
    private static void SetRunProperty(AutomationRule rule, string propertyName, object? value) =>
        ((IInterceptorSubject)rule).Properties[propertyName].SetValue!(rule, value);

    private static (Automation Automation, AutomationRule Finished) CreateAutomation()
    {
        var started = new AutomationRule { Name = "Started" };
        var ran = new AutomationRule { Name = "Finished" };
        SetRunProperty(ran, nameof(AutomationRule.RunCount), 2L);
        SetRunProperty(ran, nameof(AutomationRule.LastRunOutcome), AutomationRunOutcome.DryRun);
        SetRunProperty(ran, nameof(AutomationRule.LastRunMessage), "Would run ChangeState(Idle)");
        var automation = TestAutomations.Create(created => created.Rules = new Dictionary<string, AutomationRule>
        {
            ["started"] = started,
            ["finished"] = ran
        });

        // Registered, as the runs of a rule are listed only for a viewer who may read its run members.
        ((IInterceptorSubject)automation).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
        return (automation, ran);
    }

    [Fact]
    public async Task WhenTheGraphHasNoHistoryStore_ThenTheLastRunOfEachRuleThatRanIsListedWithItsCaption()
    {
        // Arrange
        var (automation, _) = CreateAutomation();

        // Act
        var result = await RecentRuns.LoadAsync(automation, new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), FixedPermissions.Unrestricted, Now, CancellationToken.None);

        // Assert
        Assert.False(result.HasHistory);
        Assert.Null(result.Error);
        Assert.False(result.IsBehind);
        Assert.Equal("Without a history store: the last run of each rule.", result.Caption);
        Assert.Equal([new RunEntry(null, "Finished", AutomationRunOutcome.DryRun, "Would run ChangeState(Idle)")], result.Runs.ToArray());
    }

    [Fact]
    public async Task WhenARuleRunsAgainWithoutAHistoryStore_ThenTheKeyChangesAndTheNextLoadListsTheNewRun()
    {
        // Arrange
        var (automation, finished) = CreateAutomation();
        var keyBefore = RecentRuns.GetKey(automation);

        // Act
        SetRunProperty(finished, nameof(AutomationRule.RunCount), 3L);
        SetRunProperty(finished, nameof(AutomationRule.LastRunOutcome), AutomationRunOutcome.Succeeded);
        SetRunProperty(finished, nameof(AutomationRule.LastRunMessage), "Ran ChangeState(Idle)");
        var keyAfter = RecentRuns.GetKey(automation);
        var result = await RecentRuns.LoadAsync(automation, new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), FixedPermissions.Unrestricted, Now, CancellationToken.None);

        // Assert
        Assert.NotEqual(keyBefore, keyAfter);
        Assert.Equal([new RunEntry(null, "Finished", AutomationRunOutcome.Succeeded, "Ran ChangeState(Idle)")], result.Runs.ToArray());
    }

    [Fact]
    public async Task WhenTheViewerMayNotReadTheOutcomeOfARuleWithoutAHistoryStore_ThenItsLastRunIsNotListed()
    {
        // Arrange
        var (automation, finished) = CreateAutomation();
        var permissions = new TestUserPermissions();
        permissions.CannotRead.Add(finished.TryGetRegisteredSubject()!.TryGetProperty(nameof(AutomationRule.LastRunOutcome))!);

        // Act
        var result = await RecentRuns.LoadAsync(automation, new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), permissions, Now, CancellationToken.None);

        // Assert
        Assert.Empty(result.Runs);
    }

    [Fact]
    public void WhenTheRunsComeFromHistory_ThenTheCaptionSaysSoAndNamesWhatHistoryCanMiss()
    {
        // Act
        var result = new RecentRunsResult(true, [], null, false);

        // Assert
        Assert.Equal("From history: the runs of the last seven days. Runs within about 250 ms can show as one, and a crash can drop runs.", result.Caption);
    }

    [Theory]
    [InlineData(true, 3, "3")]
    [InlineData(true, RecentRuns.MaxRuns, "20+")]
    [InlineData(false, RecentRuns.MaxRuns, "20")]
    public void WhenTheRunsAreCounted_ThenAFullListFromHistoryHasAPlus(bool hasHistory, int count, string expected)
    {
        // Arrange
        var run = new RunEntry(DateTimeOffset.UnixEpoch, "Rule", AutomationRunOutcome.Succeeded, null);
        var result = new RecentRunsResult(hasHistory, Enumerable.Repeat(run, count).ToArray(), null, false);

        // Act
        var text = RecentRuns.FormatCount(result);

        // Assert
        Assert.Equal(expected, text);
    }
}
