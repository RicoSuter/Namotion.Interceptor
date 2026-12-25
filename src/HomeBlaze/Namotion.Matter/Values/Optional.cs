namespace Namotion.Matter.Values;

/// <summary>
/// A struct field that is both optional and nullable, so that an absent field and a null value differ. <see cref="Absent"/>,
/// also the default value, leaves the field out when writing; a present value is written, also when it is null.
/// </summary>
/// <typeparam name="T">The nullable type of the field's value.</typeparam>
public readonly struct Optional<T> : IEquatable<Optional<T>>
{
    private readonly T _value;

    /// <summary>Creates a present field.</summary>
    /// <param name="value">The value, which can be null.</param>
    public Optional(T value)
    {
        _value = value;
        IsPresent = true;
    }

    /// <summary>Gets an absent field, the default value.</summary>
    /// <remarks>
    /// Use it instead of <c>default</c> where the target type is not spelled out: in
    /// <c>OpenDuration = useDefault ? default : duration</c> with a <c>TimeSpan?</c> duration, <c>default</c> is a null
    /// <c>TimeSpan?</c> and converts to a present null.
    /// </remarks>
    public static Optional<T> Absent => default;

    /// <summary>Gets whether the field is present.</summary>
    public bool IsPresent { get; }

    /// <summary>Gets the value of a present field, which can be null.</summary>
    /// <exception cref="InvalidOperationException">The field is absent.</exception>
    public T Value => IsPresent ? _value : throw new InvalidOperationException("The field is absent.");

    /// <summary>Creates a present field.</summary>
    /// <param name="value">The value, which can be null.</param>
    public static implicit operator Optional<T>(T value) => new(value);

    /// <summary>Returns whether two fields are equal: both absent, or both present with equal values.</summary>
    public static bool operator ==(Optional<T> left, Optional<T> right) => left.Equals(right);

    /// <summary>Returns whether two fields differ.</summary>
    public static bool operator !=(Optional<T> left, Optional<T> right) => !left.Equals(right);

    /// <inheritdoc />
    public bool Equals(Optional<T> other)
        => IsPresent == other.IsPresent && (!IsPresent || EqualityComparer<T>.Default.Equals(_value, other._value));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Optional<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => IsPresent ? HashCode.Combine(true, _value) : 0;

    /// <summary>Returns the value's text form, <c>null</c> for a null value or <c>absent</c>.</summary>
    public override string ToString() => IsPresent ? _value?.ToString() ?? "null" : "absent";
}
