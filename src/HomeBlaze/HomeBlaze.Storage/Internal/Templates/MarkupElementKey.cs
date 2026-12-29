namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>
/// Identifies an element at the top of a block by its markup with its expressions, and by its number among equal ones.
/// </summary>
internal sealed record MarkupElementKey(string Source, int Number)
{
    // Blazor asks for the hash code on every render, and the source can be a whole drawing.
    private readonly int _hashCode = HashCode.Combine(Source, Number);

    public override int GetHashCode() => _hashCode;
}
