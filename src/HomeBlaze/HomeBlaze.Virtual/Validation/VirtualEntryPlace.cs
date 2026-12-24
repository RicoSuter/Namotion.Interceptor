namespace HomeBlaze.Virtual.Validation;

/// <summary>Where an entry of the properties of a virtual subject is.</summary>
internal enum VirtualEntryPlace
{
    /// <summary>An entry of the virtual subject itself.</summary>
    Root,

    /// <summary>An entry of a nested subject.</summary>
    Nested,

    /// <summary>An attribute of a property.</summary>
    Attribute,

    /// <summary>An entry of the children of a dictionary.</summary>
    Item,

    /// <summary>An attribute of an entry of the children of a dictionary.</summary>
    ItemAttribute
}
