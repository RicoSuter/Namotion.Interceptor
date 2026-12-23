using System;
using BenchmarkDotNet.Attributes;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Benchmark.Models;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Benchmark;

/// <summary>
/// Resolutions of the absolute path of one sensor in a <see cref="PathGraph"/>, three steps from the root, from a
/// component (no read recorder) and from a derived getter.
/// </summary>
[MemoryDiagnoser]
public class SubjectPathResolverBenchmark
{
    private static readonly string SensorPath = PathGraph.GetSensorPath(35);
    private static readonly string[] Names = ["a", "b"];

    private PathGraph _graph = null!;
    private Node _device = null!;
    private Node _sensor = null!;
    private Node _replacement = null!;
    private PathWatcher _watcher = null!;
    private Node _node = null!;
    private int _index;

    [GlobalSetup(Targets = [nameof(ComponentResolveSubjectFromCache), nameof(ComponentGetPathFromCache)])]
    public void SetupComponent()
    {
        SetupGraph();
    }

    [GlobalSetup(Targets = [nameof(DerivedAbsolutePathFromCache), nameof(DerivedAbsolutePathAfterTargetReplaced)])]
    public void SetupDerivedAbsolutePath()
    {
        SetupGraph();
        var resolver = _graph.Resolver;
        _watcher = _graph.CreateWatcher(() => resolver.ResolveSubject(SensorPath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted));
    }

    [GlobalSetup(Target = nameof(DerivedGetPathFromCache))]
    public void SetupDerivedGetPath()
    {
        SetupGraph();
        var resolver = _graph.Resolver;
        var sensor = _sensor;
        _watcher = _graph.CreateWatcher(() => resolver.GetPath(sensor, PathStyle.Canonical));
    }

    /// <summary>Builds no resolver, so that the change of a resolver cannot reach this row's setup either.</summary>
    [GlobalSetup(Target = nameof(PlainPropertyWrite))]
    public void SetupNoiseReference()
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking();

        _node = new Node(context) { Name = Names[0] };
    }

    private void SetupGraph()
    {
        _graph = new PathGraph();
        _device = _graph.GetDevice(35);
        _sensor = _device.Child!;
        _replacement = new Node { Name = "replacement" };

        if (!ReferenceEquals(_graph.Resolver.ResolveSubject(SensorPath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted), _sensor))
        {
            throw new InvalidOperationException($"{SensorPath} does not resolve to the sensor.");
        }
    }

    [Benchmark]
    public IInterceptorSubject? ComponentResolveSubjectFromCache() => _graph.Resolver.ResolveSubject(SensorPath, PathStyle.Canonical, relativeTo: null, FixedPermissions.Unrestricted);

    [Benchmark]
    public string? ComponentGetPathFromCache() => _graph.Resolver.GetPath(_sensor, PathStyle.Canonical);

    /// <summary>Recalculates a derived property for a reason other than its path; the cache hit replays the route.</summary>
    [Benchmark]
    public void DerivedAbsolutePathFromCache() => _watcher.Trigger++;

    /// <summary>As <see cref="DerivedAbsolutePathFromCache"/>, with <c>GetPath</c> instead of a path.</summary>
    [Benchmark]
    public void DerivedGetPathFromCache() => _watcher.Trigger++;

    /// <summary>Replaces the sensor on the path, which recalculates the derived property once, with a cache miss.</summary>
    [Benchmark]
    public void DerivedAbsolutePathAfterTargetReplaced()
    {
        var next = ReferenceEquals(_device.Child, _sensor) ? _replacement : _sensor;
        _device.Child = next;
    }

    /// <summary>A noise reference that the resolver cannot reach, see docs/benchmarking.md.</summary>
    [Benchmark]
    public void PlainPropertyWrite() => _node.Name = Names[_index++ & 1];
}
