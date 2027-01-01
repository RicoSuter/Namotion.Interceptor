using System.Diagnostics;
using Namotion.Interceptor.Authorization.Internal;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization.Tests.Evaluation;

public class ConsistentReadTests
{
    [Fact]
    public void WhenAThreadIsSuspendedInTheMiddleOfItsChange_ThenTheReadWaitsForItsEnd()
    {
        // Arrange
        var registry = new ChangingRegistry(TimeSpan.FromMilliseconds(5));
        var read = new ConsistentRead(registry);

        // Act
        var hasBegun = read.TryBegin();
        var hasEnded = read.TryEnd();

        // Assert
        Assert.True(hasBegun);
        Assert.True(hasEnded);
    }

    [Fact]
    public void WhenAChangeNeverEnds_ThenTheReadGivesUp()
    {
        // Arrange
        var read = new ConsistentRead(new ChangingRegistry(Timeout.InfiniteTimeSpan));

        // Act
        var hasBegun = read.TryBegin();

        // Assert
        Assert.False(hasBegun);
    }

    /// <summary>A registry in the middle of a change that ends the given time after the first read of its version.</summary>
    private sealed class ChangingRegistry(TimeSpan duration) : ISubjectRegistry
    {
        private long? _start;

        public long StructureVersion
        {
            get
            {
                _start ??= Stopwatch.GetTimestamp();
                var isChanging = duration == Timeout.InfiniteTimeSpan || Stopwatch.GetElapsedTime(_start.Value) < duration;
                return isChanging ? 1 : 2;
            }
        }

        public IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> KnownSubjects => throw new NotSupportedException();

        public RegisteredSubject? TryGetRegisteredSubject(IInterceptorSubject subject) => throw new NotSupportedException();
    }
}
