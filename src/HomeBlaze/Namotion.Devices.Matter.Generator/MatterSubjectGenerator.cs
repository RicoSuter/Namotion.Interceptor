using Namotion.Devices.Matter.Generator.States;
using Namotion.Matter.Generator;

namespace Namotion.Devices.Matter.Generator;

/// <summary>Generates the cluster subjects of Namotion.Devices.Matter from the data model embedded in Namotion.Matter.Generator.</summary>
public static class MatterSubjectGenerator
{
    /// <summary>The command that regenerates the checked-in files, run from the repository root.</summary>
    public const string RegenerateCommand = "dotnet run --project src/HomeBlaze/Namotion.Devices.Matter.Generator -- src/HomeBlaze/Namotion.Devices.Matter/Clusters";

    /// <summary>Generates every file, keyed by file name, with "\n" line endings.</summary>
    public static IReadOnlyDictionary<string, string> Generate() => SubjectCodeWriter.Generate(DataModelLoader.LoadBuiltIn(), OperationLists.LoadBuiltIn(), StateLists.LoadBuiltIn());
}
