using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Tests.Models;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Registry.Tests;

/// <summary>
/// Two subjects whose derived properties read each other's properties are recalculated at the same time, each
/// after a write to the other subject, or whose derived setters write properties the other subject depends on. A
/// barrier holds both evaluations or setters until each has started, so the accesses of the other subject overlap on
/// every run.
/// </summary>
public class DerivedCrossSubjectDeadlockTests
{
    // Two sequential barrier timeouts, plus margin, so that a run whose accesses did not overlap completes and fails on
    // the phase assertion rather than here.
    private static readonly TimeSpan CompletionTimeout = TestTimeouts.Default * 3;

    [Fact]
    public async Task WhenGeneratedDerivedPropertiesOfTwoSubjectsReadEachOtherConcurrently_ThenBothWritesComplete()
    {
        // Arrange
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        var first = new LinkedNode(context);
        var second = new LinkedNode(context);
        first.Other = second;
        second.Other = first;

        var barrier = new Barrier(2);
        first.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);
        second.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);

        // Act
        var firstWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => first.Value = 1, "first writer");
        var secondWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => second.Value = 2, "second writer");

        // Assert
        await Task.WhenAll(firstWrite, secondWrite).WaitAsync(CompletionTimeout);
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.Equal(2, first.OtherValue);
        Assert.Equal(1, second.OtherValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenDynamicDerivedPropertiesOfTwoSubjectsReadEachOtherConcurrently_ThenBothWritesComplete(bool hasReadInterceptor)
    {
        // Arrange
        var context = CreateContext(hasReadInterceptor);
        var first = new PlainLinkedNode(context);
        var second = new PlainLinkedNode(context);
        first.Other = second;
        second.Other = first;
        var firstOtherValue = AddOtherValue(first);
        var secondOtherValue = AddOtherValue(second);

        var barrier = new Barrier(2);
        first.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);
        second.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);

        // Act
        var firstWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => first.Value = 1, "first writer");
        var secondWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => second.Value = 2, "second writer");

        // Assert
        await Task.WhenAll(firstWrite, secondWrite).WaitAsync(CompletionTimeout);
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.Equal(2, firstOtherValue.GetValue());
        Assert.Equal(1, secondOtherValue.GetValue());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenDynamicDerivedAttributesOfTwoSubjectsReadEachOtherConcurrently_ThenBothWritesComplete(bool hasReadInterceptor)
    {
        // Arrange
        var context = CreateContext(hasReadInterceptor);
        var first = new PlainLinkedNode(context);
        var second = new PlainLinkedNode(context);
        first.Other = second;
        second.Other = first;
        var firstOtherValue = AddOtherValueAttribute(first);
        var secondOtherValue = AddOtherValueAttribute(second);

        var barrier = new Barrier(2);
        first.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);
        second.BeforeReadingOther = CreateOneTimeBarrierWait(barrier);

        // Act
        var firstWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => first.Value = 1, "first writer");
        var secondWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => second.Value = 2, "second writer");

        // Assert
        await Task.WhenAll(firstWrite, secondWrite).WaitAsync(CompletionTimeout);
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.Equal(2, firstOtherValue.GetValue());
        Assert.Equal(1, secondOtherValue.GetValue());
    }

    [Fact]
    public async Task WhenDynamicDerivedSettersOfTwoSubjectsWriteEachOtherConcurrently_ThenBothWritesComplete()
    {
        // Arrange
        var context = CreateContext(hasReadInterceptor: false);
        var first = new PlainLinkedNode(context);
        var second = new PlainLinkedNode(context);
        first.Other = second;
        second.Other = first;

        var barrier = new Barrier(2);
        var firstBound = AddBoundOtherValue(first, barrier);
        var secondBound = AddBoundOtherValue(second, barrier);

        // Act
        var firstWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => firstBound.SetValue(1), "first writer");
        var secondWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => secondBound.SetValue(2), "second writer");

        // Assert
        await Task.WhenAll(firstWrite, secondWrite).WaitAsync(CompletionTimeout);
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.Equal(1, second.Value);
        Assert.Equal(2, first.Value);
        Assert.Equal(1, firstBound.GetValue());
        Assert.Equal(2, secondBound.GetValue());
    }

    [Fact]
    public async Task WhenDynamicDerivedSettersOfTwoSubjectsTriggerRecalculationsOfEachOtherConcurrently_ThenBothWritesComplete()
    {
        // Arrange
        var context = CreateContext(hasReadInterceptor: false);
        var first = new PlainLinkedNode(context);
        var second = new PlainLinkedNode(context);
        var firstTarget = new PlainLinkedNode(context);
        var secondTarget = new PlainLinkedNode(context);

        // Each subject watches the target that the other subject's setter writes, so the write inside a setter
        // recalculates and publishes a derived property of the other subject.
        var firstWatch = first.TryGetRegisteredSubject()!.AddDerivedProperty("Watch", typeof(int), _ => secondTarget.Value);
        var secondWatch = second.TryGetRegisteredSubject()!.AddDerivedProperty("Watch", typeof(int), _ => firstTarget.Value);

        var barrier = new Barrier(2);
        var firstWriter = AddWriter(first, firstTarget, barrier);
        var secondWriter = AddWriter(second, secondTarget, barrier);

        // Act
        var firstWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => firstWriter.SetValue(1), "first writer");
        var secondWrite = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => secondWriter.SetValue(2), "second writer");

        // Assert
        await Task.WhenAll(firstWrite, secondWrite).WaitAsync(CompletionTimeout);
        Assert.Equal(1, barrier.CurrentPhaseNumber);
        Assert.Equal(2, firstWatch.GetValue());
        Assert.Equal(1, secondWatch.GetValue());
    }

    // The read recorder puts an interceptor in the read chain, so that its terminal is the one that runs.
    private static IInterceptorSubjectContext CreateContext(bool hasReadInterceptor)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        return hasReadInterceptor ? context.WithReadPropertyRecorder() : context;
    }

    private static RegisteredSubjectProperty AddOtherValue(PlainLinkedNode node) =>
        node.TryGetRegisteredSubject()!.AddDerivedProperty("OtherValue", typeof(int), ReadOtherValue);

    private static RegisteredSubjectProperty AddOtherValueAttribute(PlainLinkedNode node) =>
        node.TryGetRegisteredSubject()!.TryGetProperty(nameof(PlainLinkedNode.Value))!
            .AddDerivedAttribute("OtherValue", typeof(int), ReadOtherValue, null);

    // A two-way binding to the other node's value.
    private static RegisteredSubjectProperty AddBoundOtherValue(PlainLinkedNode node, Barrier barrier)
    {
        var waitAtBarrier = CreateOneTimeBarrierWait(barrier);
        return node.TryGetRegisteredSubject()!.AddDerivedProperty("Bound", typeof(int),
            subject => ((PlainLinkedNode)subject).Other?.Value ?? 0,
            (subject, value) =>
            {
                waitAtBarrier();
                ((PlainLinkedNode)subject).Other!.Value = (int)value!;
            });
    }

    private static RegisteredSubjectProperty AddWriter(PlainLinkedNode node, PlainLinkedNode target, Barrier barrier)
    {
        var waitAtBarrier = CreateOneTimeBarrierWait(barrier);
        return node.TryGetRegisteredSubject()!.AddDerivedProperty("Writer", typeof(int),
            _ => target.Value,
            (_, value) =>
            {
                waitAtBarrier();
                target.Value = (int)value!;
            });
    }

    // Only the first access waits, so that a later read does not wait for a partner that never comes. A wait that times
    // out withdraws its signal, leaves the barrier in phase 0 and lets the thread go on, and a partner that arrives later
    // waits a full timeout of its own, so a run whose accesses did not overlap fails on the phase assertion. The tests
    // do not dispose the barrier, because a late thread may still wait on it.
    private static Action CreateOneTimeBarrierWait(Barrier barrier)
    {
        var hasWaited = 0;
        return () =>
        {
            if (Interlocked.Exchange(ref hasWaited, 1) == 0)
            {
                barrier.SignalAndWait(TestTimeouts.Default);
            }
        };
    }

    private static object? ReadOtherValue(IInterceptorSubject subject)
    {
        var self = (PlainLinkedNode)subject;
        var other = self.Other;
        self.BeforeReadingOther?.Invoke();
        return other?.Value ?? 0;
    }
}
