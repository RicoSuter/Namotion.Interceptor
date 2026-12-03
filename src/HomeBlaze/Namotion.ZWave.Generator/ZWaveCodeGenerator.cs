using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;
using Namotion.ZWave.Generator.Registries;
using Namotion.ZWave.Generator.Writing;

namespace Namotion.ZWave.Generator;

/// <summary>
/// Generates the command class code of Namotion.ZWave and the test samples from the embedded definitions.
/// </summary>
internal static class ZWaveCodeGenerator
{
    public const string LibraryDirectory = "Namotion.ZWave/CommandClasses/Generated";
    public const string TestDirectory = "Namotion.ZWave.Tests/CommandClasses/Generated";

    /// <summary>Gets the directories, relative to src/HomeBlaze, whose *.g.cs files the generator owns.</summary>
    public static IReadOnlyList<string> OutputDirectories { get; } = [LibraryDirectory, TestDirectory];

    /// <summary>
    /// Generates every file, keyed by its path relative to src/HomeBlaze with "/" separators, with "\n" line endings.
    /// </summary>
    /// <exception cref="InvalidDataException">The definitions or overrides cannot be generated.</exception>
    public static IReadOnlyDictionary<string, string> Generate()
    {
        var commandClasses = ZWaveDefinitions.LoadCommandClasses();
        var registries = ZWaveRegistries.Load();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [$"{LibraryDirectory}/ZWaveCommandClassId.g.cs"] = CommandClassIdWriter.Write(commandClasses)
        };

        var plans = ValueReportPlanner.Apply(CommandPlanner.Plan(commandClasses));
        ValueUnitTables.ThrowIfUnused(plans);
        foreach (var plan in plans)
        {
            files[$"{LibraryDirectory}/{plan.Name}.g.cs"] = CommandClassFileWriter.Write(plan);
        }

        files[$"{LibraryDirectory}/ZWaveCommandDecoder.g.cs"] = DecoderWriter.Write(plans);
        files[$"{LibraryDirectory}/ValueReportGets.g.cs"] = ValueReportGetsWriter.Write(plans);
        files[$"{LibraryDirectory}/ZWaveSensorTypes.g.cs"] = RegistryWriter.WriteSensorTypes(registries.SensorTypes);
        files[$"{LibraryDirectory}/ZWaveMeterTypes.g.cs"] = RegistryWriter.WriteMeterTypes(registries.MeterTypes);
        files[$"{LibraryDirectory}/ZWaveNotificationTypes.g.cs"] = RegistryWriter.WriteNotificationTypes(registries.NotificationTypes);
        files[$"{TestDirectory}/ZWaveCommandSamples.g.cs"] = SampleWriter.Write(plans);

        return files;
    }
}
