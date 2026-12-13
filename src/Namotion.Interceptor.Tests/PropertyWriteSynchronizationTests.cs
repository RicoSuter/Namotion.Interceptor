using Namotion.Interceptor.Interceptors;

namespace Namotion.Interceptor.Tests;

/// <summary>
/// The write terminal runs the write delegate and commits under the subject's lock. The registry's dynamic derived
/// properties rely on that to release the lock around their setter.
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

    [Fact]
    public void WhenWriteValueRuns_ThenTheWriteIsCommittedOnlyAfterIt()
    {
        // Arrange
        var (subject, executor) = CreateSubject(null);
        long? revisionDuringWrite = null;

        // Act
        executor.SetPropertyValue(nameof(WideValueSubject.Value), WideValue.Filled(1), default,
            (writtenSubject, _) => revisionDuringWrite = ReadCommitRevision(writtenSubject));

        // Assert
        Assert.Equal(0, revisionDuringWrite);
        AssertCommitRevision(subject, 1);
    }

    private static long ReadCommitRevision(IInterceptorSubject subject)
    {
        var property = new PropertyReference(subject, nameof(WideValueSubject.Value));
        return property.TryGetWriteState(includeSourceCommitsInRevision: true, out var revision, out _) ? revision : 0;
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
