using System.Reactive.Concurrency;
using System.Reflection;
using System.Runtime.CompilerServices;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Derived;

namespace HomeBlaze.Virtual.Tests;

public class VirtualSubjectLeakTests
{
    private static readonly FieldInfo HostField = typeof(VirtualSubject).GetField("_host", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo RuntimeField = typeof(VirtualEntryHost).GetField("_runtime", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };

    private static VirtualProperty Binding(string path) => new() { Path = path, DataType = VirtualDataType.Number };

    // Every kind of entry: absolute and relative expressions, bindings, an integral, an attribute and a nested subject that reads up.
    private static Dictionary<string, VirtualProperty> CreateEntries(int iteration) => new()
    {
        ["Double"] = Expression($"/Meter/Power * {iteration + 2}"),
        ["Relative"] = Expression("../Meter/Power + 1"),
        ["Bound"] = Binding("/Meter/Power"),
        ["Sum"] = new VirtualProperty { Integral = "/Meter/Power", DataType = VirtualDataType.Number, State = new VirtualState() },
        ["Mode"] = new VirtualProperty
        {
            Path = "/Meter/Mode",
            DataType = VirtualDataType.Number,
            Attributes = new Dictionary<string, VirtualProperty> { ["Scaled"] = Expression("/Meter/Power / 10") }
        },
        ["Group"] = new VirtualProperty
        {
            Properties = new Dictionary<string, VirtualProperty>
            {
                ["Inner"] = Expression("/Meter/Power - 1"),
                ["Up"] = Expression("../Bound * 3")
            }
        }
    };

    // Not inlined, so that no local of the caller keeps the replaced instances alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] ReplaceVirtualSubject(VirtualTestGraph graph, int iteration)
    {
        var subject = graph.CreateVirtualSubject(CreateEntries(iteration));
        graph.Add("Virtual", subject);

        var registered = subject.TryGetRegisteredSubject()!;
        Assert.NotNull(registered.TryGetProperty("Double")!.GetValue());
        registered.TryGetProperty("Bound")!.SetValue((decimal)(iteration + 10));
        var node = (IInterceptorSubject)registered.TryGetProperty("Group")!.GetValue()!;
        Assert.NotNull(node.TryGetRegisteredSubject()!.TryGetProperty("Up")!.GetValue());

        return [new WeakReference(subject), new WeakReference(node), new WeakReference(RuntimeField.GetValue(HostField.GetValue(subject)))];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountUsedBy(TestMeter meter)
    {
        var registered = meter.TryGetRegisteredSubject()!;
        return registered.TryGetProperty("Power")!.Reference.GetUsedByProperties().Count +
               registered.TryGetProperty("Mode")!.Reference.GetUsedByProperties().Count;
    }

    [Fact]
    public void WhenAVirtualSubjectIsReplacedRepeatedly_ThenTheReplacedInstancesAreCollected()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var meter = new TestMeter { Power = 100 };
        graph.Add("Meter", meter);
        using var subscription = graph.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(_ => { });
        var references = new List<WeakReference>();
        references.AddRange(ReplaceVirtualSubject(graph, 0));
        var usedByOfOneSubject = CountUsedBy(meter);

        // Act
        for (var iteration = 1; iteration < 20; iteration++)
        {
            references.AddRange(ReplaceVirtualSubject(graph, iteration));
            meter.Power = iteration;
            meter.Mode = iteration;
        }

        var usedByAfterReplacing = CountUsedBy(meter);
        graph.Remove("Virtual");
        meter.Power = 1234;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Assert
        Assert.Equal(usedByOfOneSubject, usedByAfterReplacing);
        Assert.Equal(0, CountUsedBy(meter));
        Assert.DoesNotContain(references, reference => reference.IsAlive);
    }
}
