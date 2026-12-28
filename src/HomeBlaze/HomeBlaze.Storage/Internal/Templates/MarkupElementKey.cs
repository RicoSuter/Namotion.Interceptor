namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>Identifies an element at the top of a block by its markup and by its number among those with the same markup.</summary>
internal sealed class MarkupElementKey(string markup, int number) : IEquatable<MarkupElementKey>
{
    // Blazor asks for the hash code on every render, and the markup can be a whole drawing.
    private readonly int _hashCode = HashCode.Combine(markup, number);

    private readonly string _markup = markup;
    private readonly int _number = number;

    public bool Equals(MarkupElementKey? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && _hashCode == other._hashCode && _number == other._number && _markup == other._markup);

    public override bool Equals(object? obj) => Equals(obj as MarkupElementKey);

    public override int GetHashCode() => _hashCode;
}
