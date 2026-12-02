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
        { typeof(CheckOfAnotherProperty), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(CheckOfAnotherSubject), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueOfAnUncheckedChild), typeof(SampleSubject), nameof(SampleSubject.Child) },
        { typeof(ChildInRead), typeof(SampleSubject), nameof(SampleSubject.Child) },
        { typeof(ValueInTheFallback), typeof(SampleSubject), nameof(SampleSubject.Child) },
        { typeof(GetterInvoked), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(GetterPassedToAnotherMethod), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(GetterAlsoInvoked), typeof(SampleSubject), nameof(SampleSubject.Level) },
        { typeof(CapturingLambdaInvoked), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInAHelperClass), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInAChildComponent), typeof(SampleSubject), nameof(SampleSubject.Name) },
        { typeof(ValueInABaseClass), typeof(SampleSubject), nameof(SampleSubject.Name) },
    };

    [Theory]
    [InlineData(typeof(CheckedReads))]
    [InlineData(typeof(CheckedPermissionReads))]
    public void WhenEveryReadIsChecked_ThenNoneIsFound(Type component)
    {
        // Act
        var reads = Scan(component);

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

    private static IReadOnlySet<UncheckedRead> Scan(Type component)
    {
        var assemblies = new HashSet<Assembly> { component.Assembly };
        return new ComponentReadScanner(assemblies, new SubjectTypes(assemblies), _ => true).FindUncheckedReads(component);
    }
}
