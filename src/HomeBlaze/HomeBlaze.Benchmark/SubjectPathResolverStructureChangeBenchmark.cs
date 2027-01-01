using System;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Benchmark.Models;

namespace HomeBlaze.Benchmark;

/// <summary>
/// A structure change away from every path while <see cref="DerivedPathCount"/> derived properties resolve absolute
/// paths of a <see cref="PathGraph"/>.
/// </summary>
[MemoryDiagnoser]
public class SubjectPathResolverStructureChangeBenchmark
{
    private PathGraph _graph = null!;
    private Node _extra = null!;
    private PathWatcher[] _watchers = [];

    [Params(0, 10, 100)]
    public int DerivedPathCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _graph = new PathGraph();
        _extra = new Node { Name = "extra" };

        var resolver = _graph.Resolver;
        _watchers = new PathWatcher[DerivedPathCount];
        for (var index = 0; index < DerivedPathCount; index++)
        {
            var path = PathGraph.GetSensorPath(index);
            _watchers[index] = _graph.CreateWatcher(() => resolver.ResolveSubject(path, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
        }

        CheckWatchers();
    }

    /// <summary>Checks that the watchers, held in a field to stay alive for the whole run, still resolve their sensors.</summary>
    [GlobalCleanup]
    public void CheckWatchers()
    {
        for (var index = 0; index < _watchers.Length; index++)
        {
            if (!ReferenceEquals(_watchers[index].Resolved, _graph.GetDevice(index).Child))
            {
                throw new InvalidOperationException($"{PathGraph.GetSensorPath(index)} does not resolve to the sensor.");
            }
        }
    }

    [Benchmark]
    public void AttachAndDetachElsewhere()
    {
        _graph.Slot.Child = _extra;
        _graph.Slot.Child = null;
    }
}
