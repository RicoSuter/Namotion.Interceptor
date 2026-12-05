namespace Namotion.Matter.Generator;

/// <summary>Turns matter.js property names, the wire names of matterjs-server, into C# identifiers.</summary>
public static class MatterNames
{
    /// <summary>Gets the property name matter.js uses unless the model states another: the name with a lower case first letter.</summary>
    public static string ToPropertyName(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>
    /// Converts a property name to a C# identifier, such as <c>moveToLevel</c> to <c>MoveToLevel</c>. A name starting
    /// with a digit gets a leading underscore.
    /// </summary>
    /// <exception cref="InvalidDataException">The name is not a valid identifier once converted.</exception>
    public static string ToIdentifier(string propertyName)
    {
        if (propertyName.Length == 0 || !propertyName.All(char.IsAsciiLetterOrDigit))
        {
            throw new InvalidDataException($"'{propertyName}' cannot be converted to a C# identifier.");
        }

        return char.IsAsciiDigit(propertyName[0]) ? "_" + propertyName : char.ToUpperInvariant(propertyName[0]) + propertyName[1..];
    }
}
