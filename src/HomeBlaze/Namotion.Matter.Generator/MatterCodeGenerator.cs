namespace Namotion.Matter.Generator;

/// <summary>Generates the Matter protocol types of Namotion.Matter from the embedded data model.</summary>
public static class MatterCodeGenerator
{
    /// <summary>The command that regenerates the checked-in files, run from the repository root.</summary>
    public const string RegenerateCommand = "dotnet run --project src/HomeBlaze/Namotion.Matter.Generator -- src/HomeBlaze/Namotion.Matter/Clusters";

    /// <summary>Generates every file, keyed by file name, with "\n" line endings.</summary>
    public static IReadOnlyDictionary<string, string> Generate() => ClusterCodeWriter.Generate(DataModelLoader.LoadBuiltIn());
}
