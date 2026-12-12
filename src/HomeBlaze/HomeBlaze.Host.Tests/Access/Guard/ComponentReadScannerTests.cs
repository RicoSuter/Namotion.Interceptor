using System.Reflection;
using Namotion.Interceptor.Registry.Abstractions;
using static HomeBlaze.Host.Tests.Access.Guard.ComponentReadSamples;

namespace HomeBlaze.Host.Tests.Access.Guard;

public class ComponentReadScannerTests
{
    public static TheoryData<Type, Type, string> UncheckedReads() => new()
    {
        { typeof(RenderedValue), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ComputedValue), typeof(SampleSubject), nameof(SampleSubject.Level) },
        { typeof(ValueInACondition), typeof(SampleSubject), nameof(SampleSubject.IsOn) },
        { typeof(ValueInAPattern), typeof(SampleSubject), nameof(SampleSubject.Level) },
        { typeof(ValueInALambda), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInAnAsyncMethod), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueGuardedByAnotherCheck), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueOfAnInterface), typeof(ISampleState), nameof(ISampleState.Level) },
        { typeof(ValueOfARegisteredProperty), typeof(RegisteredSubjectProperty), "GetValue()" },
        { typeof(MethodOfTheSubject), typeof(SampleSubject), "Describe()" },
        { typeof(ValueOfAnUncheckedChild), typeof(SampleSubject), nameof(SampleSubject.Child) },
        { typeof(ValueOfAShownChild), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInTheFallback), typeof(SampleSubject), nameof(SampleSubject.Child) },
        { typeof(CollectionOfAnInterface), typeof(SampleSubject), nameof(SampleSubject.States) },
        { typeof(DictionaryOfAnInterface), typeof(SampleSubject), nameof(SampleSubject.StatesByName) },
        { typeof(GetterTextOfAnotherProperty), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(MethodGroupGetter), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(MethodGroupGetterAlsoCalled), typeof(SampleSubject), nameof(SampleSubject.Level) },
        { typeof(ChainedGetter), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(GetterInvoked), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(GetterPassedToAnotherMethod), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(GetterAlsoInvoked), typeof(SampleSubject), nameof(SampleSubject.Level) },
        { typeof(CapturingLambdaInvoked), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInAHelperClass), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInAChildComponent), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInABaseClass), typeof(SampleSubject), nameof(SampleSubject.Name) },
    };

    [Fact]
    public void WhenEveryReadIsChecked_ThenNoneIsFound()
    {
        // Act
        var reads = Scan(typeof(CheckedReads));

        // Assert
        Assert.Empty(reads);
    }

    [Theory]
    [MemberData(nameof(UncheckedReads))]
    public void WhenAReadIsNotChecked_ThenItIsFound(Type component, Type subjectType, string member)
    {
        // Act
        var reads = Scan(component);

        // Assert
        Assert.Contains(reads, read => read.SubjectType == subjectType && read.Member == member);
    }

    [Fact]
    public void WhenAComponentCallsAHelperThatIsNotFollowed_ThenOnlyItsUncheckedMethodsAreFound()
    {
        // Act
        var checkedReads = Scan(typeof(CheckedHelperCalled), type => type != typeof(SampleCheckedHelper));
        var uncheckedReads = Scan(typeof(UncheckedMethodOfACheckedHelperCalled), type => type != typeof(SampleCheckedHelper));

        // Assert
        Assert.Empty(checkedReads);
        Assert.Equal([new UncheckedRead(typeof(ComponentReadSamples), typeof(SampleCheckedHelper), "ReadUnchecked()")], uncheckedReads);
    }

    private static IReadOnlySet<UncheckedRead> Scan(Type component, Func<Type, bool>? isFollowed = null)
    {
        var assemblies = new HashSet<Assembly> { component.Assembly };
        return new ComponentReadScanner(assemblies, new SubjectTypes(assemblies), isFollowed ?? (_ => true)).FindUncheckedReads(component);
    }
}
