using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Benchmark;

#pragma warning disable CS8618

/// <summary>
/// Evaluates a policy of 25 rules against a graph of 50 floors with 40 lamps each (2050 subjects), the shape a
/// browse of a building would produce. Every lamp's <see cref="Lamp.IsOn"/> carries the opt-in tag <c>unfiltered</c>,
/// so every question an allow rule matches runs the opt-in check.
/// </summary>
[MemoryDiagnoser]
public class AuthorizationBenchmark
{
    private static readonly PermissionAction Execute = new("execute");

    private AuthorizationPolicy _policy;
    private AuthorizationPolicy _readPathDenyPolicy;
    private AuthorizationPolicy _sharedPolicy;
    private RegisteredSubjectProperty _lampBrightness;
    private RegisteredSubjectProperty _restrictedLampBrightness;
    private RegisteredSubjectProperty _sharedLampBrightness;
    private RegisteredSubject[] _subjects;

    [GlobalSetup]
    public void Setup()
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        var building = new Building(context);
        var floors = new Dictionary<string, Floor>();
        for (var floor = 0; floor < 50; floor++)
        {
            var lamps = new Dictionary<string, Lamp>();
            for (var lamp = 0; lamp < 40; lamp++)
            {
                lamps[$"Lamp{lamp}"] = new Lamp();
            }

            floors[$"Floor{floor}"] = new Floor { Lamps = lamps };
        }

        building.Floors = floors;

        var allow = new List<PermissionRule>
        {
            new() { Tags = ["state"], Actions = [PermissionAction.Read] },
            new() { Tags = ["subjects"], Actions = [PermissionAction.Read] },
            new() { Tags = ["unfiltered"], Actions = [PermissionAction.Read] },
            new() { Types = [typeof(ILamp).FullName!], Paths = ["**.Brightness", "**.IsOn"], Actions = [PermissionAction.Write, Execute] }
        };
        var deny = new List<PermissionRule>();
        for (var i = 0; i < 10; i++)
        {
            allow.Add(new PermissionRule { Paths = [$"Floors[Floor{i}].**.Set*"], Actions = [Execute] });
            deny.Add(new PermissionRule { Paths = [$"Floors[Floor{40 + i}].**"], Actions = [PermissionAction.Write, Execute] });
        }

        deny.Add(new PermissionRule { Tags = ["secret"], Actions = [PermissionAction.Read, PermissionAction.Write] });

        var role = new AuthorizationRole { Name = "Operator", Allow = [.. allow], Deny = [.. deny] };
        _policy = AuthorizationDefinition.Create([role], [], [PermissionAction.Read, PermissionAction.Write, Execute], DefaultPathProvider.Instance, building, new TagProvider()).Compile(["Operator"]);

        var sharedLamp = new Lamp();
        var sharedBuilding = new SharedBuilding(context)
        {
            Floors = new Dictionary<string, Floor> { ["Floor5"] = new Floor { Lamps = new Dictionary<string, Lamp> { ["Lamp4"] = sharedLamp } } },
            Favorites = new Dictionary<string, Lamp> { ["Shared"] = sharedLamp }
        };
        _sharedPolicy = AuthorizationDefinition.Create([role], [], [PermissionAction.Read, PermissionAction.Write, Execute], DefaultPathProvider.Instance, sharedBuilding, new TagProvider()).Compile(["Operator"]);
        _sharedLampBrightness = Member(sharedLamp, nameof(Lamp.Brightness));

        deny.Add(new PermissionRule { Paths = ["Floors[Floor49].**"], Actions = [PermissionAction.Read] });
        var readPathDenyRole = new AuthorizationRole { Name = "Operator", Allow = [.. allow], Deny = [.. deny] };
        _readPathDenyPolicy = AuthorizationDefinition.Create([readPathDenyRole], [], [PermissionAction.Read, PermissionAction.Write, Execute], DefaultPathProvider.Instance, building, new TagProvider()).Compile(["Operator"]);

        _lampBrightness = Member(building.Floors["Floor5"].Lamps["Lamp3"], nameof(Lamp.Brightness));
        _restrictedLampBrightness = Member(building.Floors["Floor45"].Lamps["Lamp3"], nameof(Lamp.Brightness));

        var subjects = new List<RegisteredSubject> { building.TryGetRegisteredSubject()! };
        foreach (var floor in building.Floors.Values)
        {
            subjects.Add(floor.TryGetRegisteredSubject()!);
            foreach (var lamp in floor.Lamps.Values)
            {
                subjects.Add(lamp.TryGetRegisteredSubject()!);
            }
        }

        _subjects = subjects.ToArray();
    }

    [Benchmark]
    public bool ReadByTag() => _policy.CanRead(_lampBrightness);

    /// <summary>The deny rules have only path selectors, so the subject's paths are enumerated to prove none matches; this is the cost of path-only deny rules.</summary>
    [Benchmark]
    public bool WriteNotUnderDeniedPath() => _policy.CanWrite(_lampBrightness);

    /// <summary>As <see cref="WriteNotUnderDeniedPath"/>, on a small graph of its own where the lamp is also held in the favorites, so both of its paths are searched.</summary>
    [Benchmark]
    public bool WriteNotUnderDeniedPathWithTwoParents() => _sharedPolicy.CanWrite(_sharedLampBrightness);

    /// <summary>Stops at the first matching path deny rule.</summary>
    [Benchmark]
    public bool WriteDeniedByPath() => _policy.CanWrite(_restrictedLampBrightness);

    /// <summary>Reachability through readable links; no path rule applies to read, so nothing is enumerated.</summary>
    [Benchmark]
    public bool CanReadSubject() => _policy.IsReadable(_lampBrightness.Parent);

    [Benchmark]
    public int BrowseShapedEvaluation() => Browse(_policy);

    /// <summary>A read deny with paths, so the subject's paths are needed for its members and for every link to the root.</summary>
    [Benchmark]
    public bool CanReadSubjectUnderReadPathDeny() => _readPathDenyPolicy.IsReadable(_lampBrightness.Parent);

    [Benchmark]
    public int BrowseShapedEvaluationUnderReadPathDeny() => Browse(_readPathDenyPolicy);

    private int Browse(AuthorizationPolicy policy)
    {
        var readable = 0;
        foreach (var subject in _subjects)
        {
            if (!policy.IsReadable(subject))
            {
                continue;
            }

            foreach (var member in subject.Properties)
            {
                if (policy.CanRead(member))
                {
                    readable++;
                }
            }
        }

        return readable;
    }

    private static RegisteredSubjectProperty Member(IInterceptorSubject subject, string name)
        => subject.TryGetRegisteredSubject()!.TryGetProperty(name) ?? throw new InvalidOperationException(name);

    private sealed class TagProvider : IMemberTagProvider
    {
        private static readonly ImmutableArray<string> State = ["state"];
        private static readonly ImmutableArray<string> Subjects = ["subjects"];
        private static readonly ImmutableArray<string> Secret = ["state", "secret"];
        private static readonly ImmutableArray<string> Unfiltered = ["state", "unfiltered"];

        public ImmutableArray<string> OptOutTags => ["state", "subjects", "secret"];

        public ImmutableArray<string> OptInTags => ["unfiltered"];

        public ImmutableArray<string> GetTags(RegisteredSubjectProperty member)
        {
            if (member.CanContainSubjects)
            {
                return Subjects;
            }

            return member.Name switch
            {
                nameof(Lamp.Secret) => Secret,
                nameof(Lamp.IsOn) => Unfiltered,
                _ => State
            };
        }
    }
}

public interface ILamp
{
    bool IsOn { get; set; }

    int Brightness { get; set; }
}

[InterceptorSubject]
public partial class Building
{
    public Building()
    {
        Floors = [];
    }

    public partial Dictionary<string, Floor> Floors { get; set; }
}

[InterceptorSubject]
public partial class SharedBuilding
{
    public SharedBuilding()
    {
        Floors = [];
        Favorites = [];
    }

    public partial Dictionary<string, Floor> Floors { get; set; }

    public partial Dictionary<string, Lamp> Favorites { get; set; }
}

[InterceptorSubject]
public partial class Floor
{
    public Floor()
    {
        Lamps = [];
    }

    public partial Dictionary<string, Lamp> Lamps { get; set; }
}

[InterceptorSubject]
public partial class Lamp : ILamp
{
    public partial bool IsOn { get; set; }

    public partial int Brightness { get; set; }

    public partial string? Secret { get; set; }
}
