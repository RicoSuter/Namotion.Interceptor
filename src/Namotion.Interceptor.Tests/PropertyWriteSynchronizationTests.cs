using Namotion.Interceptor.Interceptors;

namespace Namotion.Interceptor.Tests;

/// <summary>
/// The write terminal stores a value under the subject's lock, while a derived property, which has no backing storage,
/// runs its setter without it. Both commit under the lock.
/// </summary>
public class PropertyWriteSynchronizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenPropertyValueIsSet_ThenWriteValueRunsUnderTheSubjectLock(bool hasWriteInterceptor)
    {
        // Arrange
        var interceptor = new CountingWriteInterceptor();
        var (subject, executor) = CreateSubject(hasWriteInterceptor ? interceptor : null);
        bool? isLocked = null;

        // Act
        var isWritten = executor.SetPropertyValue(nameof(WideValueSubject.Value), WideValue.Filled(1), default,
            (writtenSubject, _) => isLocked = Monitor.IsEntered(writtenSubject.SyncRoot));

        // Assert
        Assert.True(isWritten);
        Assert.True(isLocked);
        Assert.Equal(1, ((InterceptorExecutor)executor).Revision);
        Assert.Equal(hasWriteInterceptor ? 1 : 0, interceptor.Writes);
        AssertCommitRevision(subject, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenDerivedPropertyValueIsSet_ThenWriteValueRunsWithoutTheSubjectLockAndTheWriteCommits(bool hasWriteInterceptor)
    {
        // Arrange
        var interceptor = new CountingWriteInterceptor();
        var (subject, executor) = CreateSubject(hasWriteInterceptor ? interceptor : null);
        bool? isLocked = null;

        // Act
        var isWritten = executor.SetDerivedPropertyValue(nameof(WideValueSubject.Value), WideValue.Filled(1), default,
            (writtenSubject, _) => isLocked = Monitor.IsEntered(writtenSubject.SyncRoot));

        // Assert
        Assert.True(isWritten);
        Assert.False(isLocked);
        Assert.Equal(1, ((InterceptorExecutor)executor).Revision);
        Assert.Equal(hasWriteInterceptor ? 1 : 0, interceptor.Writes);
        AssertCommitRevision(subject, 1);
    }

    private static void AssertCommitRevision(IInterceptorSubject subject, long expectedRevision)
    {
        var property = new PropertyReference(subject, nameof(WideValueSubject.Value));
        Assert.True(property.TryGetWriteState(includeSourceCommitsInRevision: true, out var revision, out _));
        Assert.Equal(expectedRevision, revision);
    }

    private static (IInterceptorSubject Subject, IInterceptorExecutor Executor) CreateSubject(IWriteInterceptor? writeInterceptor)
    {
        var context = InterceptorSubjectContext.Create();
        if (writeInterceptor is not null)
        {
            context.WithService(() => writeInterceptor, _ => false);
        }

        IInterceptorSubject subject = new WideValueSubject(context);
        return (subject, (IInterceptorExecutor)subject.Context);
    }

    private sealed class CountingWriteInterceptor : IWriteInterceptor
    {
        public int Writes { get; private set; }

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            Writes++;
            next(ref context);
        }
    }
}
