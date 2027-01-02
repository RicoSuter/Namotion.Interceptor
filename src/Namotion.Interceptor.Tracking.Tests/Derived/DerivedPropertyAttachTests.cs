using System.Reactive.Concurrency;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Derived;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking.Parent;
using Namotion.Interceptor.Tracking.Tests.Change;
using Namotion.Interceptor.Tracking.Tests.Models;
using static Namotion.Interceptor.Tracking.Tests.Derived.DerivedPropertyTestHelpers;

namespace Namotion.Interceptor.Tracking.Tests.Derived;

[Collection(PerPropertySubscriptionCollection.Name)]
public class DerivedPropertyAttachTests
{
    public DerivedPropertyAttachTests() => PropertyChangeSubscriptions.ResetForTests();

    [Fact]
    public void WhenASourceIsWrittenWhileItsSubjectAttachesBeforeTheDerivedPropertyIsAttached_ThenTheDerivedChangeIsPublished()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);
        var parent = new Person(context);
        var child = new Person();
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () => child.FirstName = "Ann"));

        // Act
        parent.Father = child;

        // Assert: the structural write is announced first, then the changes its attach caused.
        Assert.Equal(
        [
            "Father: null -> Ann",
            "FirstName: null -> Ann",
            "FullName: NA -> Ann",
            "FullNameWithPrefix: Mr. NA -> Mr. Ann"
        ], changes.Select(Describe).ToArray());
    }

    [Fact]
    public void WhenAnotherThreadWritesASourceWhileItsSubjectAttaches_ThenTheDerivedChangeIsPublished()
    {
        // Arrange: a write of another thread does not wait for the attaching thread's lifecycle lock.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(change =>
        {
            lock (changes)
            {
                changes.Add(change);
            }
        });
        var parent = new Person(context);
        var child = new Person();
        var isWritten = false;
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () =>
            isWritten = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => child.FirstName = "Ann").Wait(TestTimeouts.Default)));

        // Act
        parent.Father = child;

        // Assert
        Assert.True(isWritten);
        Assert.Contains("FullName: NA -> Ann", changes.Select(Describe));
        Assert.Contains("FullNameWithPrefix: Mr. NA -> Mr. Ann", changes.Select(Describe));
    }

    [Fact]
    public void WhenADerivedValueDoesNotChangeWhileItsSubjectAttaches_ThenTheAttachPublishesNoDerivedChange()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);
        var parent = new Person(context);
        var child = new Person { FirstName = "Ann" };

        // Act
        parent.Father = child;

        // Assert
        Assert.Equal(["Father: null -> Ann"], changes.Select(Describe).ToArray());
        Assert.Equal("Ann", child.FullName);
    }

    [Fact]
    public void WhenASourceWrittenWhileItsSubjectAttachesChangesTheDerivedValueBack_ThenTheAttachPublishesNoDerivedChange()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);
        var parent = new Person(context);
        var child = new Person { FirstName = "Ann" };
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () =>
        {
            child.FirstName = "Bob";
            child.FirstName = "Ann";
        }));

        // Act
        parent.Father = child;

        // Assert
        Assert.Equal(
        [
            "Father: null -> Ann",
            "FirstName: Ann -> Bob",
            "FirstName: Bob -> Ann"
        ], changes.Select(Describe).ToArray());
    }

    [Fact]
    public void WhenASourceIsWrittenAfterTheDerivedValueWasPublishedOnAttach_ThenTheNextChangeStartsFromThePublishedValue()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var changes = new List<SubjectPropertyChange>();
        context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(changes.Add);
        var parent = new Person(context);
        var child = new Person();
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () => child.FirstName = "Ann"));
        parent.Father = child;
        changes.Clear();

        // Act
        child.LastName = "Smith";

        // Assert
        Assert.Contains("FullName: Ann -> Ann Smith", changes.Select(Describe));
    }

    [Fact]
    public void WhenAGetterReadsItsParent_ThenTheAttachAndAMovePublishTheChange()
    {
        // Arrange: the graph state of the worker's ancestors is a tracked dependency, which the attach moves.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var first = new EvaluatorRoot(context) { Anchor = 1 };
        var second = new EvaluatorRoot(context) { Anchor = 2 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = worker => worker.TryGetFirstParent<EvaluatorRoot>()?.Anchor ?? -1;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);

        // Act
        first.Machine = machine;
        second.Machine = machine;
        first.Machine = null;

        // Assert
        Assert.Equal([(-1, 1), (1, 2)], published.ToArray());
    }

    [Fact]
    public void WhenAGetterBuildsAnArrayAndNothingItReadsIsWritten_ThenAttachesPublishNothingAndEvaluateTwiceEach()
    {
        // Arrange: an array has no value equality, so each evaluation differs from the one before the attach.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var evaluations = 0;
        machine.Worker.ObjectEvaluator = _ =>
        {
            evaluations++;
            return new[] { 1 };
        };
        var changes = SubscribeToChanges(context);

        // Act
        for (var attach = 0; attach < 3; attach++)
        {
            root.Machine = machine;
            root.Machine = null;
        }

        // Assert
        Assert.DoesNotContain(changes, change => change.Property.Name == nameof(EvaluatorWorker.ObjectResult));
        Assert.Equal(6, evaluations);
    }

    [Fact]
    public void WhenAGetterCountsItsEvaluationsAndNothingItReadsIsWritten_ThenTheAttachPublishesNothing()
    {
        // Arrange: the value comes from state that is not followed.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var counter = 0;
        machine.Worker.Evaluator = _ => ++counter;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);

        // Act
        root.Machine = machine;

        // Assert
        Assert.Empty(published);
        Assert.Equal(2, counter);
    }

    [Fact]
    public void WhenTheGetterThrowsBeforeTheAttachAndASourceIsWrittenWhileItAttaches_ThenTheChangeStaysUnpublished()
    {
        // Arrange: without a parent the getter throws, so there is no value before the attach to publish the change
        // from (the documented gap).
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = worker => worker.TryGetFirstParent<EvaluatorRoot>()!.Anchor;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => root.Anchor = 2));

        // Act
        root.Machine = machine;

        // Assert
        Assert.Empty(published);
        Assert.Equal(2, machine.Worker.Result);
    }

    [Fact]
    public void WhenAPropertyWithABaselineIsDetachedWithoutBeingAttached_ThenTheBaselineAndItsDependenciesAreCleared()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = _ => root.Anchor;
        var result = new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result));
        DerivedPropertyOwnership.CaptureAttachBaseline(result);

        // Act
        DerivedPropertyOwnership.Detach(result, onlyIfSubjectIsDetached: false);

        // Assert
        Assert.False(result.TryGetDerivedPropertyData()!.HasAttachBaseline);
        Assert.DoesNotContain(result, new PropertyReference(root, nameof(EvaluatorRoot.Anchor)).GetUsedByProperties().Items.ToArray());
    }

    [Fact]
    public async Task WhenAnotherThreadWritesTheSourcesWhileTheValueBeforeTheAttachIsEvaluated_ThenAValueMixedFromBothWritesIsNotPublished()
    {
        // Arrange: the anchors are equal before and after the writes, and differ for an evaluation that reads one before them.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var otherRoot = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        var gate = new EvaluationGate();
        machine.Worker.Evaluator = _ =>
        {
            var anchor = root.Anchor;
            gate.PauseAttachBaselineIfArmed();
            return otherRoot.Anchor - anchor;
        };
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        gate.Arm();

        // Act
        var attach = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => root.Machine = machine);
        var isPaused = gate.Paused.Wait(TestTimeouts.Default);
        root.Anchor = 2;
        otherRoot.Anchor = 2;
        gate.Resume.Set();
        await attach.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isPaused);
        Assert.False(gate.HasTimedOut);
        Assert.Empty(published);
        Assert.Equal(0, machine.Worker.Result);
    }

    [Fact]
    public void WhenADetachThatKeepsAnAttachedSubjectRunsWhileTheSubjectAttaches_ThenTheAttachKeepsItsBaselineAndPublishesTheChange()
    {
        // Arrange: the detach stands for one of an earlier graph whose check found the subject detached before this
        // attach attached it again.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = _ => root.Anchor;
        var result = new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result));
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        var hadBaseline = false;
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () =>
        {
            DerivedPropertyOwnership.Detach(result, onlyIfSubjectIsDetached: true);
            hadBaseline = result.TryGetDerivedPropertyData()!.HasAttachBaseline;
            root.Anchor = 2;
        }));

        // Act
        root.Machine = machine;

        // Assert
        Assert.True(hadBaseline);
        Assert.Equal([(1, 2)], published.ToArray());
    }

    [Fact]
    public void WhenAGetterAttachesAnotherSubject_ThenThatSubjectIsEvaluatedOnceByItsAttach()
    {
        // Arrange: a second evaluation per level would multiply the evaluations of getters that attach nested subjects.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var otherRoot = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var nestedMachine = new EvaluatorMachine();
        var outerEvaluations = new List<bool>();
        var nestedEvaluations = new List<bool>();
        nestedMachine.Worker.Evaluator = _ =>
        {
            nestedEvaluations.Add(IsAttachBaseline);
            return 0;
        };
        machine.Worker.Evaluator = _ =>
        {
            if (IsAttachBaseline && otherRoot.Machine is null)
            {
                otherRoot.Machine = nestedMachine;
            }

            outerEvaluations.Add(IsAttachBaseline);
            return 0;
        };

        // Act
        root.Machine = machine;

        // Assert
        Assert.Equal([true, false], outerEvaluations.ToArray());
        Assert.Equal([false], nestedEvaluations.ToArray());
    }

    [Fact]
    public async Task WhenASourceWriteLandedButIsStillInItsObserversWhileTheSubjectAttaches_ThenTheDerivedChangeIsPublished()
    {
        // Arrange: the attach evaluates the new value of the source before the write moved the source's version.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var parent = new Person(context);
        var child = new Person();
        var published = new List<string>();
        using var fullNameSubscription = new PropertyReference(child, nameof(Person.FullName)).SubscribeInline(
            (in SubjectPropertyChange change) => published.Add(Describe(change)));
        var isAttached = new TaskCompletionSource();
        var isLanded = new TaskCompletionSource();
        using var firstNameSubscription = new PropertyReference(child, nameof(Person.FirstName)).SubscribeInline(
            (in SubjectPropertyChange _) =>
            {
                isLanded.SetResult();
                isAttached.Task.Wait(TestTimeouts.Default);
            });
        var write = Task.CompletedTask;
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () =>
        {
            write = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => child.FirstName = "Ann");
            isLanded.Task.Wait(TestTimeouts.Default);
        }));

        // Act
        parent.Father = child;
        isAttached.SetResult();
        await write.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(["FullName: NA -> Ann"], published);
    }

    [Fact]
    public void WhenAValueDiffersForAnUntrackedReasonAndLaterChanges_ThenTheChangeStartsFromTheAttachedValue()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        var untracked = 10;
        machine.Worker.Evaluator = _ => root.Anchor + untracked;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => untracked = 20));
        root.Machine = machine;
        var publishedOnAttach = published.Count;

        // Act: the value returns to the one from before the attach.
        untracked = 10;
        new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result)).RecalculateDerivedProperty();

        // Assert
        Assert.Equal(0, publishedOnAttach);
        Assert.Equal([(21, 11)], published.ToArray());
    }

    [Fact]
    public void WhenARecalculationIsRequestedWhileTheSubjectAttaches_ThenTheChangeOfTheUntrackedStateIsPublished()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var untracked = 1;
        machine.Worker.Evaluator = _ => untracked;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () =>
        {
            untracked = 2;
            new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result)).RecalculateDerivedProperty();
        }));

        // Act
        root.Machine = machine;

        // Assert
        Assert.Equal([(1, 2)], published.ToArray());
    }

    [Fact]
    public void WhenTheAttachEvaluationThrows_ThenTheFirstSuccessPublishesTheChangeFromTheValueBeforeTheAttach()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 5 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = _ => root.Anchor < 0 ? throw new InvalidOperationException("Not ready.") : root.Anchor;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => root.Anchor = -1));
        root.Machine = machine;

        // Act: the default of the type, which would equal the value of a property that never had one.
        root.Anchor = 0;

        // Assert
        Assert.Equal([(5, 0)], published.ToArray());
    }

    [Fact]
    public void WhenDependenciesSwitchAndTheirVersionsSumToTheSameValue_ThenTheChangeIsPublished()
    {
        // Arrange: the read of the root's anchor (version 0) is replaced by one of the other root's (version 0).
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 5 };
        var otherRoot = new EvaluatorRoot(context) { Anchor = 7 };
        var machine = new EvaluatorMachine();
        var usesOther = false;
        machine.Worker.Evaluator = _ => usesOther ? otherRoot.Anchor : root.Anchor;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => usesOther = true));

        // Act
        root.Machine = machine;

        // Assert
        Assert.Equal([(5, 7)], published.ToArray());
    }

    [Fact]
    public void WhenAGetterCreatesAChildLazilyWhileARootWithAnotherChildAttaches_ThenTheCreatedChildAttaches()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var root = new Person { Father = new Person() };
        var lazyChild = new Person();
        ((IInterceptorSubject)root).AddProperties(new SubjectPropertyMetadata(
            "Lazy", typeof(string), [new DerivedAttribute()], _ => (root.Mother ??= lazyChild).FirstName, null, isIntercepted: true, isDynamic: true));

        // Act
        ((IInterceptorSubject)root).Context.AddFallbackContext(context);

        // Assert
        Assert.Equal(1, lazyChild.GetReferenceCount());
    }

    [Fact]
    public void WhenAComparisonOfTheValueAttachesASubject_ThenTheDerivedPropertyKeepsItsDependencies()
    {
        // Arrange: the attach compares its value with the one from before the attach.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var otherRoot = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        machine.Worker.ObjectEvaluator = _ => new ComparedValue(root.Anchor, () => otherRoot.Machine ??= new EvaluatorMachine());

        // Act
        root.Machine = machine;

        // Assert
        Assert.NotNull(otherRoot.Machine);
        Assert.Equal(
            [new PropertyReference(root, nameof(EvaluatorRoot.Anchor))],
            new PropertyReference(machine.Worker, nameof(EvaluatorWorker.ObjectResult)).GetRequiredProperties().ToArray());
    }

    [Fact]
    public void WhenASubjectAttachesToAnotherGraphWhileItAttaches_ThenTheValueBeforeTheFirstAttachIsKept()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var otherContext = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var parent = new Person(context);
        var otherParent = new Person(otherContext);
        var child = new Person();
        var published = new List<string>();
        using var subscription = new PropertyReference(child, nameof(Person.FullName)).SubscribeInline(
            (in SubjectPropertyChange change) => published.Add(Describe(change)));
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () =>
        {
            child.FirstName = "Ann";
            otherParent.Father = child;
        }));

        // Act
        parent.Father = child;

        // Assert
        Assert.Equal(["FullName: NA -> Ann"], published);
    }

    [Fact]
    public void WhenAStructuralWriteChangesADerivedValueOnAttach_ThenTheDerivedChangeCarriesTheTimestampOfTheWrite()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = worker => worker.TryGetFirstParent<EvaluatorRoot>()?.Anchor ?? -1;
        var changes = SubscribeToChanges(context);

        // Act
        root.Machine = machine;

        // Assert
        var machineChange = Assert.Single(changes, change => change.Property.Name == nameof(EvaluatorRoot.Machine));
        var resultChange = Assert.Single(changes, change => change.Property.Name == nameof(EvaluatorWorker.Result));
        Assert.Equal(machineChange.ChangedTimestamp, resultChange.ChangedTimestamp);
    }

    [Fact]
    public void WhenADerivedPropertyWasAddedToTheSubject_ThenItsChangeWhileTheSubjectAttachesIsPublished()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var parent = new Person(context);
        var child = new Person();
        ((IInterceptorSubject)child).AddProperties(new SubjectPropertyMetadata(
            "Own", typeof(string), [new DerivedAttribute()], _ => "Own " + child.FirstName, null, isIntercepted: true, isDynamic: true));
        var published = new List<string>();
        using var subscription = new PropertyReference(child, "Own").SubscribeInline(
            (in SubjectPropertyChange change) => published.Add(Describe(change)));
        context.AddService<ILifecycleHandler>(new AttachingHook(child, () => child.FirstName = "Ann"));

        // Act
        parent.Father = child;

        // Assert
        Assert.Equal(["Own: Own  -> Own Ann"], published);
    }

    [Fact]
    public void WhenAnAttachPublishedNothing_ThenItKeepsNoValueFromBeforeTheAttach()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        var parent = new Person(context);
        var child = new Person { FirstName = "Ann" };

        // Act
        parent.Father = child;

        // Assert
        var data = new PropertyReference(child, nameof(Person.FullName)).TryGetDerivedPropertyData()!;
        Assert.False(data.HasAttachBaseline);
        Assert.Null(data.AttachBaseline);
    }

    [Fact]
    public async Task WhenAnotherThreadWritesTheSourceWhileTheValueBeforeTheAttachIsEvaluated_ThenALaterChangeStartsFromTheWrittenValue()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        var gate = new EvaluationGate();
        machine.Worker.Evaluator = _ =>
        {
            var anchor = root.Anchor;
            gate.PauseAttachBaselineIfArmed();
            return anchor;
        };
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => root.Anchor = 3));
        gate.Arm();

        // Act
        var attach = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => root.Machine = machine);
        var isPaused = gate.Paused.Wait(TestTimeouts.Default);
        root.Anchor = 2;
        gate.Resume.Set();
        await attach.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isPaused);
        Assert.False(gate.HasTimedOut);
        Assert.Equal([(2, 3)], published.ToArray());
    }

    [Fact]
    public void WhenAnAttachedSubjectAttachesToAnotherGraph_ThenNoValueFromBeforeThatAttachIsRecorded()
    {
        // Arrange
        var parent = new Person(InterceptorSubjectContext.Create().WithFullPropertyTracking());
        var otherParent = new Person(InterceptorSubjectContext.Create().WithFullPropertyTracking());
        var child = new Person { FirstName = "Ann" };
        parent.Father = child;

        // Act
        otherParent.Father = child;

        // Assert
        Assert.False(new PropertyReference(child, nameof(Person.FullName)).TryGetDerivedPropertyData()!.HasAttachBaseline);
    }

    [Fact]
    public void WhenDerivedPropertiesAreNotTracked_ThenAnAttachDoesNotEvaluateThem()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithLifecycle().WithContextInheritance().WithParents();
        var root = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var evaluations = 0;
        machine.Worker.Evaluator = _ => ++evaluations;

        // Act
        root.Machine = machine;

        // Assert
        Assert.Equal(0, evaluations);
        Assert.Null(new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result)).TryGetDerivedPropertyData());
    }

    [Fact]
    public void WhenTheComparisonWithTheValueBeforeTheAttachThrows_ThenTheAttachCommitsItsValueAndKeepsTheEarlierOne()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 1 };
        var machine = new EvaluatorMachine();
        machine.Worker.ObjectEvaluator = _ =>
            new ComparedValue(root.Anchor, () => throw new InvalidOperationException("Comparison failed."));

        // Act
        root.Machine = machine;

        // Assert
        var data = new PropertyReference(machine.Worker, nameof(EvaluatorWorker.ObjectResult)).TryGetDerivedPropertyData()!;
        Assert.True(data.HasValue);
        Assert.False(data.IsFaulted);
        Assert.True(data.HasAttachBaseline);
    }

    [Fact]
    public void WhenAValueDiffersForAnUntrackedReasonAndItsSourceWasWrittenBefore_ThenTheAttachPublishesNothing()
    {
        // Arrange: another derived property follows the source, so that its writes are counted.
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context);
        var reader = new EvaluatorMachine();
        reader.Worker.Evaluator = _ => root.Anchor;
        root.Machine = reader;
        root.Anchor = 1;
        root.Anchor = 2;
        var otherRoot = new EvaluatorRoot(context);
        var machine = new EvaluatorMachine();
        var untracked = 10;
        machine.Worker.Evaluator = _ => root.Anchor + untracked;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => untracked = 20));

        // Act
        otherRoot.Machine = machine;

        // Assert
        Assert.Empty(published);
    }

    [Fact]
    public void WhenTheAttachEvaluationThrowsAndTheValueReturnsToTheOneBeforeTheAttach_ThenNothingIsPublished()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents();
        var root = new EvaluatorRoot(context) { Anchor = 5 };
        var machine = new EvaluatorMachine();
        machine.Worker.Evaluator = _ => root.Anchor < 0 ? throw new InvalidOperationException("Not ready.") : root.Anchor;
        var published = new List<(int OldValue, int NewValue)>();
        using var subscription = RecordResultChanges(machine, published);
        context.AddService<ILifecycleHandler>(new AttachingHook(machine.Worker, () => root.Anchor = -1));
        root.Machine = machine;

        // Act
        root.Anchor = 5;

        // Assert
        Assert.Empty(published);
    }

    private static IDisposable RecordResultChanges(EvaluatorMachine machine, List<(int OldValue, int NewValue)> published) =>
        new PropertyReference(machine.Worker, nameof(EvaluatorWorker.Result)).SubscribeInline((in SubjectPropertyChange change) =>
            published.Add((change.GetOldValue<int>(), change.GetNewValue<int>())));

    private static string Describe(SubjectPropertyChange change) =>
        $"{change.Property.Name}: {change.GetOldValue<object?>() ?? "null"} -> {change.GetNewValue<object?>() ?? "null"}";

    private sealed class ComparedValue(int value, Action onCompare)
    {
        private readonly int _value = value;

        public override bool Equals(object? obj)
        {
            onCompare();
            return obj is ComparedValue other && other._value == _value;
        }

        public override int GetHashCode() => _value;
    }

    /// <summary>
    /// Runs an action once when the subject attaches, after context inheritance published its writes and before its
    /// properties are attached.
    /// </summary>
    [RunsAfter(typeof(ContextInheritanceHandler))]
    private sealed class AttachingHook(IInterceptorSubject subject, Action onAttach) : ILifecycleHandler
    {
        private bool _hasRun;

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && ReferenceEquals(change.Subject, subject) && !_hasRun)
            {
                _hasRun = true;
                onAttach();
            }
        }
    }
}
