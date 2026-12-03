namespace Namotion.Matter;

/// <summary>A value sent to a node, such as a command payload or an attribute value.</summary>
public interface IMatterPayload
{
    /// <summary>Writes exactly one value, naming each struct field and closing every struct and list it opens with the matching end.</summary>
    /// <param name="writer">The writer.</param>
    void Write(IMatterValueWriter writer);
}
