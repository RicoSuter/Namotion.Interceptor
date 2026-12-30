using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Interceptor.Registry.Abstractions;

/// <summary>
/// A dynamic property with backing data that <see cref="RegisteredSubject.AddProperties"/> adds to a subject.
/// </summary>
/// <remarks>
/// One instance can be added to many subjects, which then share its type, attributes and delegates. Its delegates must then
/// use only the subject they are called with: one that captures a subject returns the value of that subject for all of
/// them and keeps it alive.
/// </remarks>
public sealed class SubjectPropertyDefinition
{
    /// <summary>
    /// Defines a dynamic property.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="type">The property type.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The custom attributes.</param>
    /// <exception cref="ArgumentException"><paramref name="attributes"/> contains a <see cref="DerivedAttribute"/>: add a derived property with <see cref="RegisteredSubject.AddDerivedProperty(string, Type, Func{IInterceptorSubject, object?}?, Action{IInterceptorSubject, object?}?, Attribute[])"/> and a derived attribute with <see cref="RegisteredSubjectProperty.AddDerivedAttribute"/>.</exception>
    /// <remarks>The delegates run under the lock of the subject they are called with and must access only the backing data. See docs/registry.md, Locking.</remarks>
    public SubjectPropertyDefinition(
        string name,
        Type type,
        Func<IInterceptorSubject, object?>? getValue,
        Action<IInterceptorSubject, object?>? setValue = null,
        params Attribute[] attributes)
        : this(name, type, getValue, getValue, setValue, attributes)
    {
        if (Metadata.IsDerived)
        {
            throw new ArgumentException($"The property '{name}' is derived and must be added with AddDerivedProperty or AddDerivedAttribute.", nameof(attributes));
        }

        AttributedPropertyName = attributes.OfType<PropertyAttributeAttribute>().FirstOrDefault()?.PropertyName;
    }

    /// <param name="name">The name of the property.</param>
    /// <param name="type">The property type.</param>
    /// <param name="getValue">Gets the value outside of the subject's lock.</param>
    /// <param name="readValue">The delegate that the read terminal calls under the subject's lock.</param>
    /// <param name="writeValue">The delegate that the write terminal calls under the subject's lock.</param>
    /// <param name="attributes">The custom attributes.</param>
    internal SubjectPropertyDefinition(
        string name,
        Type type,
        Func<IInterceptorSubject, object?>? getValue,
        Func<IInterceptorSubject, object?>? readValue,
        Action<IInterceptorSubject, object?>? writeValue,
        Attribute[] attributes)
    {
        ArgumentNullException.ThrowIfNull(name);

        GetValue = getValue;
        Metadata = new SubjectPropertyMetadata(
            name,
            type,
            attributes,
            readValue is not null ? s => ((IInterceptorExecutor)s.Context).GetPropertyValue(name, readValue) : null,
            writeValue is not null ? (s, v) => ((IInterceptorExecutor)s.Context).SetPropertyValue(name, v, getValue?.Invoke(s), writeValue) : null,
            isIntercepted: true,
            isDynamic: true);
    }

    /// <summary>
    /// Defines an attribute of the property <paramref name="propertyName"/>, as <see cref="RegisteredSubjectProperty.AddAttribute(string, Type, Func{IInterceptorSubject, object?}?, Action{IInterceptorSubject, object?}?, Attribute[])"/> adds it.
    /// </summary>
    /// <param name="propertyName">The name of the property, which the subject has or which is added in the same call.</param>
    /// <param name="attributeName">The name of the attribute.</param>
    /// <param name="type">The type of the attribute.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The .NET reflection attributes of the attribute.</param>
    /// <exception cref="ArgumentException"><paramref name="attributes"/> contains a <see cref="DerivedAttribute"/>: add a derived attribute with <see cref="RegisteredSubjectProperty.AddDerivedAttribute"/>.</exception>
    /// <remarks>The delegates run under the lock of the subject they are called with and must access only the backing data. See docs/registry.md, Locking.</remarks>
    public static SubjectPropertyDefinition CreateAttribute(
        string propertyName,
        string attributeName,
        Type type,
        Func<IInterceptorSubject, object?>? getValue,
        Action<IInterceptorSubject, object?>? setValue = null,
        params Attribute[] attributes)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        ArgumentNullException.ThrowIfNull(attributeName);

        return new SubjectPropertyDefinition(
            GetAttributePropertyName(propertyName, attributeName), type, getValue, setValue,
            [.. attributes, new PropertyAttributeAttribute(propertyName, attributeName)]);
    }

    /// <summary>Gets the name of the property that holds the attribute <paramref name="attributeName"/> of a property.</summary>
    internal static string GetAttributePropertyName(string propertyName, string attributeName) => $"{propertyName}@{attributeName}";

    internal string Name => Metadata.Name;

    /// <summary>
    /// Gets the name of the property that this attribute belongs to, or null for a property. Also null for a single
    /// property that <see cref="RegisteredSubject"/> adds, whose attributed property may be missing.
    /// </summary>
    internal string? AttributedPropertyName { get; }

    internal Func<IInterceptorSubject, object?>? GetValue { get; }

    internal SubjectPropertyMetadata Metadata { get; }
}
