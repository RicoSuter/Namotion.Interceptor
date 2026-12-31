namespace Namotion.Matter.Values;

/// <summary>Reads struct fields and writes lists for the generated types in <c>Namotion.Matter.Clusters</c>.</summary>
internal static class MatterFields
{
    /// <summary>Gets a mandatory field.</summary>
    /// <exception cref="FormatException">The field is missing or null.</exception>
    public static MatterValue Required(MatterValue value, uint tag, string name)
        => value.TryGetField(tag, name, out var field) && !field.IsNull
            ? field
            : throw new FormatException($"The mandatory field '{name}' (tag {tag}) is missing or null.");

    /// <summary>Gets an optional or nullable field, or a null value when it is missing.</summary>
    public static MatterValue Optional(MatterValue value, uint tag, string name)
        => value.TryGetField(tag, name, out var field) ? field : default;

    /// <summary>Writes a list of structs.</summary>
    public static void WriteList<T>(IMatterValueWriter writer, IReadOnlyList<T> items)
        where T : IMatterPayload
    {
        writer.WriteStartList();
        for (var index = 0; index < items.Count; index++)
        {
            items[index].Write(writer);
        }

        writer.WriteEndList();
    }
}
