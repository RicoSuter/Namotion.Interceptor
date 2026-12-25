namespace Namotion.Matter.Generator.Model.Types;

/// <summary>A type a generated class declares.</summary>
/// <param name="Name">The C# name.</param>
/// <param name="SpecificationName">The specification name, or the command or event name of a payload record.</param>
public abstract record DataTypeDefinition(string Name, string SpecificationName);
