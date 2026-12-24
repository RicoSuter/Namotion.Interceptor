using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Tests;

/// <summary>
/// Only the loads and the control of the library may send a command to a device, and its simulation must not be able to.
/// </summary>
public partial class CommandAccessTests
{
    private static readonly string[] NamespacesWithCommands = ["HomeBlaze.Energy.Loads", "HomeBlaze.Energy.Control"];

    private static readonly string[] AllowedTypes =
    [
        // The generated code of the subjects of the library uses them for their own properties.
        "IInterceptorExecutor", "InterceptorExecutor",

        // It saves the configuration file of the manager itself and reaches no device.
        "IConfigurationWriter",

        // It writes the files of the control.
        nameof(AtomicFile),

        // Immutable values and no subjects.
        nameof(LoadChanges), nameof(LoadControlStatus), nameof(Notification),

        // The test of the controllers covers it.
        nameof(IVehicleChargerCurrentLimitController)
    ];

    [Fact]
    public void WhenTheLibraryIsCompiled_ThenOnlyTheCommandsOfChargersAndControlReferenceControllers()
    {
        // Act
        var references = TypeReferences.Get(typeof(EnergyManager).Assembly);

        // Assert
        Assert.Contains(references[typeof(ChargerCommands)], IsController);
        Assert.All(references.Where(entry => entry.Value.Any(IsController)), entry => Assert.True(
            entry.Key == typeof(ChargerCommands) || IsIn(entry.Key, NamespacesWithCommands[1]), $"{entry.Key} references a controller."));
    }

    [Fact]
    public void WhenTheLibraryIsCompiled_ThenTheSimulationReferencesNothingThatSendsCommands()
    {
        // Act: the simulation only gets entries of the configuration, whose base type offers no setpoint.
        var references = TypeReferences.Get(typeof(EnergyManager).Assembly)
            .Where(entry => !NamespacesWithCommands.Any(name => IsIn(entry.Key, name)) && entry.Key != typeof(EnergyManager))
            .ToArray();

        // Assert
        Assert.Contains(references, entry => entry.Key == typeof(SimulationEngine));
        Assert.Contains(references, entry => entry.Value.Contains(typeof(FlexibleLoadAdapter)));
        Assert.All(references, entry => Assert.DoesNotContain(entry.Value, SendsCommands));
    }

    [Fact]
    public void WhenTheLibraryIsCompiled_ThenOnlyControlAppliesSetpoints()
    {
        // Act: a load that is asked for its simulated counterpart could do it otherwise.
        var assembly = typeof(EnergyManager).Assembly;
        var appliers = TypeReferences.GetUsers(assembly, nameof(ISteeredLoad.ApplyAsync), typeof(ISteeredLoad), typeof(ChargerSteering));

        // Assert
        Assert.DoesNotContain(appliers, type => !IsIn(type, NamespacesWithCommands[1]));
    }

    [Fact]
    public void WhenTheLibraryIsCompiled_ThenCommandsOfAChargerAreOnlyReachedByApplyingASetpoint()
    {
        // Act: any other way could be used by a simulated load.
        var assembly = typeof(EnergyManager).Assembly;
        var senders = TypeReferences.GetUses(assembly, typeof(ChargerCommands))
            .Where(use => use.Member != nameof(ChargerCommands.IsSteerable))
            .Select(use => (use.User, use.Method))
            .Distinct();
        var steering = TypeReferences.GetUses(assembly, typeof(ChargerSteering))
            .Where(use => !IsIn(use.User, NamespacesWithCommands[1]))
            .Select(use => (use.User, use.Member))
            .Distinct()
            .Order(Comparer<(Type User, string Member)>.Create((left, right) => string.CompareOrdinal(left.Member, right.Member)));

        // Assert
        Assert.Equal([(typeof(ChargerSteering), nameof(ChargerSteering.ApplyAsync))], senders);
        Assert.Equal([(typeof(ChargerLoad), ".ctor"), (typeof(ChargerLoad), nameof(ChargerSteering.CopyStateFrom))], steering);
    }

    [Fact]
    public void WhenTheLibraryIsCompiled_ThenItWritesNoPropertyAndInvokesNoMethodOfOtherSubjects()
    {
        // Act: this includes property setters, the registry, reflection and the metadata of the properties of a subject.
        var members = ReadMembers();

        // Assert
        Assert.Contains(members, member => member is { Type: "RegisteredSubjectProperty", Name: "get_Type" });
        Assert.DoesNotContain(members, member =>
            IsSubjectOrReflection(member.Namespace) && !AllowedTypes.Contains(member.Type) && WritingMember().IsMatch(member.Name));
    }

    private static bool IsController(Type type) =>
        type == typeof(IVehicleCharger) || (type.IsInterface && type.Name.EndsWith("Controller", StringComparison.Ordinal));

    private static bool SendsCommands(Type type) =>
        IsController(type) || type.IsAssignableTo(typeof(ISteeredLoad)) || IsIn(type, typeof(ChargerSteering).Namespace!) || IsIn(type, NamespacesWithCommands[1]);

    private static bool IsIn(Type type, string name) =>
        type.Namespace is { } actual && (actual == name || actual.StartsWith($"{name}.", StringComparison.Ordinal));

    private static bool IsSubjectOrReflection(string name) =>
        name.StartsWith("Namotion.", StringComparison.Ordinal)
        || name.StartsWith("HomeBlaze.", StringComparison.Ordinal)
        || name.StartsWith("System.Reflection", StringComparison.Ordinal);

    [GeneratedRegex("^(get_|Try)?([Ss]et|Write|Invoke|Execute)(_|[A-Z]|$)")]
    private static partial Regex WritingMember();

    private static (string Namespace, string Type, string Name)[] ReadMembers()
    {
        using var stream = File.OpenRead(typeof(EnergyManager).Assembly.Location);
        using var executable = new PEReader(stream);
        var metadata = executable.GetMetadataReader();
        return
        [
            .. metadata.MemberReferences
                .Select(metadata.GetMemberReference)
                .Where(member => member.Parent.Kind == HandleKind.TypeReference)
                .Select(member =>
                {
                    var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                    return (metadata.GetString(type.Namespace), metadata.GetString(type.Name), metadata.GetString(member.Name));
                })
        ];
    }
}
