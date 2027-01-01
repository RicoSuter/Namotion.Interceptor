using System.Reactive.Concurrency;
using System.Reflection;
using System.Runtime.CompilerServices;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Derived;
using static HomeBlaze.Virtual.Tests.Testing.TestHttpPolling;

namespace HomeBlaze.Virtual.Tests;

public class VirtualSubjectLeakTests
{
    private static readonly FieldInfo RuntimeField = typeof(VirtualSubject).GetField("_runtime", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };

    private static VirtualProperty Binding(string path) => new() { Path = path, DataType = VirtualDataType.Number };

    // Every kind of entry: absolute and relative expressions, bindings, an attribute and a nested subject that reads up.
    private static Dictionary<string, VirtualProperty> CreateEntries(int iteration) => new()
    {
        ["Double"] = Expression($"/Meter/Power * {iteration + 2}"),
        ["Relative"] = Expression("../Meter/Power + 1"),
        ["Bound"] = Binding("/Meter/Power"),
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

        return [new WeakReference(subject), new WeakReference(node), new WeakReference(RuntimeField.GetValue(subject))];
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
        // The decisions remembered for the graph before the removal are dropped by the first check after it.
        graph.Permissions.CanRead(meter.TryGetRegisteredSubject()!.TryGetProperty("Power")!);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Assert
        Assert.Equal(usedByOfOneSubject, usedByAfterReplacing);
        Assert.Equal(0, CountUsedBy(meter));
        Assert.DoesNotContain(references, reference => reference.IsAlive);
    }

    // Not inlined, so that no local of the caller keeps the subject alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddHttpSubject(VirtualTestGraph graph, TestHttpHandler handler)
    {
        var entries = CreateEntries(0);
        entries["Channels"] = new VirtualProperty { Json = "$.channels", Source = "Modem", DataType = VirtualDataType.Number };
        var subject = graph.CreateHttpSubject(handler, new Dictionary<string, HttpSource> { ["Modem"] = new() { Url = ModemUrl } }, entries);
        graph.Add("Device", subject);
        return new WeakReference(subject);
    }

    [Fact]
    public async Task WhenAnHttpSubjectIsRemovedDuringARequest_ThenItIsCollectedAfterTheRequestEnds()
    {
        // Arrange
        var graph = new VirtualTestGraph();
        var meter = new TestMeter { Power = 100 };
        graph.Add("Meter", meter);
        var handler = new TestHttpHandler();
        var answer = handler.Hold(ModemUrl, ignoreCancellation: true);
        var reference = AddHttpSubject(graph, handler);
        await AsyncTestHelpers.WaitUntilAsync(() => handler.GetRequestCount(ModemUrl) == 1);

        // Act
        graph.Remove("Device");
        // As above: the first check after the removal drops the remembered decisions.
        graph.Permissions.CanRead(meter.TryGetRegisteredSubject()!.TryGetProperty("Power")!);
        answer.SetResult(new HttpResponseMessage { Content = new StringContent("""{"channels":57}""") });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return !reference.IsAlive;
        }, message: "The removed HTTP subject was not collected");
        Assert.Equal(0, CountUsedBy(meter));
    }
}
