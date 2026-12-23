using System;
using System.Collections.Generic;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Benchmark.Models;

/// <summary>
/// A graph of <c>/Children[room0..9]/Children[device0..9]/Child</c> with a sensor at every device, plus the slot
/// <c>/Child</c> away from every path, and a <see cref="SubjectPathResolver"/> over it.
/// </summary>
public sealed class PathGraph
{
    public const int RoomCount = 10;
    public const int DeviceCountPerRoom = 10;

    private readonly Node[,] _devices = new Node[RoomCount, DeviceCountPerRoom];

    public PathGraph()
    {
        Context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        Node? root = null;
        Resolver = new SubjectPathResolver(Context, () => root);
        Context.AddService<ISubjectPathResolver>(Resolver);

        var rooms = new Dictionary<string, Node>();
        for (var room = 0; room < RoomCount; room++)
        {
            var devices = new Dictionary<string, Node>();
            for (var device = 0; device < DeviceCountPerRoom; device++)
            {
                var deviceNode = new Node { Name = $"device{device}", Child = new Node { Name = "sensor" } };
                _devices[room, device] = deviceNode;
                devices[$"device{device}"] = deviceNode;
            }

            rooms[$"room{room}"] = new Node { Name = $"room{room}", Children = devices };
        }

        Slot = new Node { Name = "slot" };
        root = new Node(Context) { Name = "root", Child = Slot, Children = rooms };
    }

    public IInterceptorSubjectContext Context { get; }

    public SubjectPathResolver Resolver { get; }

    /// <summary>A child of the root that no path passes through.</summary>
    public Node Slot { get; }

    /// <summary>Gets the device whose sensor <see cref="GetSensorPath"/> addresses for the same index.</summary>
    public Node GetDevice(int index) => _devices[index % RoomCount, index / RoomCount % DeviceCountPerRoom];

    /// <summary>Gets the absolute canonical path of the sensor of <see cref="GetDevice"/>, three steps from the root.</summary>
    public static string GetSensorPath(int index) =>
        $"/Children[room{index % RoomCount}]/Children[device{index / RoomCount % DeviceCountPerRoom}]/Child";

    /// <summary>Creates a watcher whose path is cached with its route, so that its next recalculation is a cache hit.</summary>
    public PathWatcher CreateWatcher(Func<object?> resolve)
    {
        var watcher = new PathWatcher(Context) { Resolve = resolve };
        // The first evaluation caches the path with its route, the second is served from the cache.
        watcher.Trigger++;
        watcher.Trigger++;
        return watcher;
    }
}
