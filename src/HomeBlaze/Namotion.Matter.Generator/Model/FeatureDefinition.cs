namespace Namotion.Matter.Generator.Model;

/// <summary>A feature of a cluster, a bit of its FeatureMap attribute.</summary>
public sealed record FeatureDefinition(int Bit, string Code, string Name, string SpecificationName, Conformance Conformance);
