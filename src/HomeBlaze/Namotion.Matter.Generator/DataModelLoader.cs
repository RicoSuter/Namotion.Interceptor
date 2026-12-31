using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Parsing;

namespace Namotion.Matter.Generator;

/// <summary>Loads and resolves the Matter data model.</summary>
public static class DataModelLoader
{
    /// <summary>Loads the data model and overrides embedded in the generator.</summary>
    public static DataModelDefinition LoadBuiltIn() => Load(LoadBuiltInSource(), GeneratorOverrides.LoadBuiltIn());

    /// <summary>Loads the matter.js model export embedded in the generator.</summary>
    public static DataModelSource LoadBuiltInSource()
    {
        using var stream = typeof(DataModelLoader).Assembly.GetManifestResourceStream("DataModel/matterjs-model.json")
            ?? throw new InvalidOperationException("The embedded matterjs-model.json is missing.");
        return DataModelSource.Parse(stream);
    }

    /// <summary>Resolves the data model into the generated classes.</summary>
    /// <exception cref="InvalidDataException">The data model or the overrides cannot be resolved; the message names the element.</exception>
    public static DataModelDefinition Load(DataModelSource source, GeneratorOverrides overrides) => DataModelBuilder.Build(source, overrides);
}
