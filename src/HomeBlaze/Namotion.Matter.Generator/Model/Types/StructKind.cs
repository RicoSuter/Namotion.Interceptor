namespace Namotion.Matter.Generator.Model.Types;

/// <summary>What a <see cref="StructDefinition"/> is generated for, which decides its Read and Write methods.</summary>
public enum StructKind
{
    /// <summary>A struct data type, read and written.</summary>
    Struct,

    /// <summary>The payload of a command a client sends, written.</summary>
    Request,

    /// <summary>The payload of a command a node sends, read.</summary>
    Response,

    /// <summary>The payload of an event, read.</summary>
    Event
}
