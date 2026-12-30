using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Derived;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Registry.Abstractions;

public class RegisteredSubject
{
    private readonly Lock _lock = new();

    private volatile FrozenDictionary<string, RegisteredSubjectProperty> _properties;

    // Most subjects have exactly one parent, so the first is stored inline and the
    // overflow list is allocated only on the second. Empty sentinel:
    // _firstParent.Property is null (a real entry never has a null Property).
    private SubjectPropertyParent _firstParent;
    private List<SubjectPropertyParent>? _additionalParents;

    // Raw array instead of ImmutableArray because the struct can't be read atomically;
    // the Volatile.Write publish (under _lock) pairs with the lock-free Volatile.Read
    // in the getter so readers see fully built contents.
    private SubjectPropertyParent[]? _parentsSnapshot;

    [JsonIgnore] public IInterceptorSubject Subject { get; }

    /// <summary>
    /// Gets the current reference count (number of parent references).
    /// Returns 0 if subject is not attached or lifecycle tracking is not enabled.
    /// </summary>
    public int ReferenceCount => Subject.GetReferenceCount();

    /// <summary>
    /// Gets the properties which reference this subject.
    /// One entry per property that holds the subject, with its first key or position (<c>null</c> for a subject reference).
    /// Thread-safe; reads are lock-free once the snapshot is cached.
    /// </summary>
    public ImmutableArray<SubjectPropertyParent> Parents
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            DerivedGraphDependencies.RecordRead(Subject);
            var snapshot = Volatile.Read(ref _parentsSnapshot);
            return snapshot is not null
                ? ImmutableCollectionsMarshal.AsImmutableArray(snapshot)
                : GetParentsSlow();
        }
    }

    private ImmutableArray<SubjectPropertyParent> GetParentsSlow()
    {
        lock (_lock)
        {
            var snapshot = _parentsSnapshot;
            if (snapshot is null)
            {
                snapshot = BuildParentsSnapshot();
                Volatile.Write(ref _parentsSnapshot, snapshot);
            }
            return ImmutableCollectionsMarshal.AsImmutableArray(snapshot);
        }
    }

    // Must be called under _lock. Published snapshots are never mutated in place because
    // lock-free readers rely on it: mutators invalidate and the next reader rebuilds.
    private SubjectPropertyParent[] BuildParentsSnapshot()
    {
        if (_firstParent.Property is null)
            return [];

        if (_additionalParents is null || _additionalParents.Count == 0)
            return [_firstParent];

        var array = new SubjectPropertyParent[1 + _additionalParents.Count];
        array[0] = _firstParent;
        _additionalParents.CopyTo(array, 1);
        return array;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void InvalidateParentsSnapshot() => Volatile.Write(ref _parentsSnapshot, null);

    /// <summary>The registered properties, replaced as a whole when a property is added. Not recorded.</summary>
    internal FrozenDictionary<string, RegisteredSubjectProperty> RegisteredProperties => _properties;

    /// <summary>
    /// Gets all registered properties.
    /// </summary>
    public ImmutableArray<RegisteredSubjectProperty> Properties
    {
        get
        {
            DerivedGraphDependencies.RecordRead(Subject);
            return _properties.Values;
        }
    }

    /// <summary>
    /// Gets all attributes that are attached to this property.
    /// </summary>
    public IEnumerable<RegisteredSubjectProperty> GetPropertyAttributes(string propertyName)
    {
        // Recorded when called, not when enumerated: a getter may enumerate the result after it returned.
        DerivedGraphDependencies.RecordRead(Subject);
        return GetPropertyAttributes(_properties, propertyName);
    }

    internal static IEnumerable<RegisteredSubjectProperty> GetPropertyAttributes(
        FrozenDictionary<string, RegisteredSubjectProperty> properties, string propertyName)
    {
        foreach (var property in properties.Values)
        {
            if (property.IsAttribute && property.AttributeMetadata.PropertyName == propertyName)
            {
                yield return property;
            }
        }
    }

    /// <summary>
    /// Gets a property attribute by name.
    /// </summary>
    /// <param name="propertyName">The property name.</param>
    /// <param name="attributeName">The attribute name to find.</param>
    /// <returns>The attribute property.</returns>
    public RegisteredSubjectProperty? TryGetPropertyAttribute(string propertyName, string attributeName)
    {
        DerivedGraphDependencies.RecordRead(Subject);
        foreach (var property in _properties.Values)
        {
            if (property.IsAttribute &&
                property.AttributeMetadata.PropertyName == propertyName &&
                property.AttributeMetadata.AttributeName == attributeName)
            {
                return property;
            }
        }
        return null;
    }

    /// <summary>
    /// Gets the property with the given name.
    /// </summary>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The property or null.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RegisteredSubjectProperty? TryGetProperty(string propertyName)
    {
        DerivedGraphDependencies.RecordRead(Subject);
        return _properties.GetValueOrDefault(propertyName);
    }

    public RegisteredSubject(IInterceptorSubject subject)
    {
        Subject = subject;
        _properties = subject
            .Properties
            .ToFrozenDictionary(
                p => p.Key,
                p => new RegisteredSubjectProperty(
                    this, p.Key, p.Value.Type, p.Value.Attributes));
    }

    internal void AddParent(RegisteredSubjectProperty parent, object? index)
    {
        lock (_lock)
        {
            var entry = new SubjectPropertyParent { Property = parent, Index = index };
            if (_firstParent.Property is null)
            {
                _firstParent = entry;
            }
            else
            {
                _additionalParents ??= [];
                _additionalParents.Add(entry);
            }
            InvalidateParentsSnapshot();
        }
    }

    // Matched by property alone: a subject has one parent entry per property that holds it.
    internal void RemoveParent(RegisteredSubjectProperty property)
    {
        lock (_lock)
        {
            if (_firstParent.Property == property)
            {
                PromoteFirstParentFromAdditional();
                return;
            }

            var position = IndexOfAdditionalParent(property);
            if (position >= 0)
            {
                _additionalParents!.RemoveAt(position);
                InvalidateParentsSnapshot();
            }
        }
    }

    internal void UpdateParentIndex(RegisteredSubjectProperty property, object? newIndex)
    {
        lock (_lock)
        {
            var entry = new SubjectPropertyParent { Property = property, Index = newIndex };
            if (_firstParent.Property == property)
            {
                _firstParent = entry;
                InvalidateParentsSnapshot();
                return;
            }

            var position = IndexOfAdditionalParent(property);
            if (position >= 0)
            {
                _additionalParents![position] = entry;
                InvalidateParentsSnapshot();
            }
        }
    }

    // Caller must hold _lock.
    private int IndexOfAdditionalParent(RegisteredSubjectProperty property)
    {
        if (_additionalParents is not null)
        {
            for (var i = 0; i < _additionalParents.Count; i++)
            {
                if (_additionalParents[i].Property == property)
                    return i;
            }
        }

        return -1;
    }

    // Promotes the head (not the tail) of the overflow list so the surviving parents
    // keep their insertion order. Caller must hold _lock.
    private void PromoteFirstParentFromAdditional()
    {
        if (_additionalParents is not null && _additionalParents.Count > 0)
        {
            _firstParent = _additionalParents[0];
            _additionalParents.RemoveAt(0);
        }
        else
        {
            _firstParent = default;
        }
        InvalidateParentsSnapshot();
    }

    /// <summary>
    /// Adds a dynamic derived property to the subject with tracking of dependencies.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The custom attributes.</param>
    /// <returns>The property.</returns>
    /// <exception cref="ArgumentException">The subject already has a property named <paramref name="name"/>.</exception>
    /// <remarks>The getter and setter run without the subject's lock unless the caller already holds it, and a read during the getter's own evaluation gets <c>default</c>. See docs/registry.md, Locking and Cycles.</remarks>
    public RegisteredSubjectProperty AddDerivedProperty<TProperty>(string name, 
        Func<IInterceptorSubject, TProperty?>? getValue,
        Action<IInterceptorSubject, TProperty?>? setValue = null,
        params Attribute[] attributes)
    {
        return AddProperty(name, typeof(TProperty), 
            getValue is not null ? x => (TProperty)getValue(x)! : null, 
            setValue is not null ? (x, y) => setValue(x, (TProperty)y!) : null, 
            attributes.Concat([new DerivedAttribute()]).ToArray());
    }

    /// <summary>
    /// Adds a dynamic property to the subject.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The custom attributes.</param>
    /// <returns>The property.</returns>
    /// <exception cref="ArgumentException">The subject already has a property named <paramref name="name"/>.</exception>
    /// <remarks>Without a <see cref="DerivedAttribute"/>, the delegates run under the subject's lock and must access only the backing data. See docs/registry.md, Locking.</remarks>
    public RegisteredSubjectProperty AddProperty<TProperty>(string name, 
        Func<IInterceptorSubject, TProperty?>? getValue,
        Action<IInterceptorSubject, TProperty?>? setValue = null,
        params Attribute[] attributes)
    {
        return AddProperty(name, typeof(TProperty), 
            getValue is not null ? x => (TProperty)getValue(x)! : null, 
            setValue is not null ? (x, y) => setValue(x, (TProperty)y!) : null, 
            attributes);
    }

    /// <summary>
    /// Adds a dynamic derived property to the subject with tracking of dependencies.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="type">The property type.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The custom attributes.</param>
    /// <returns>The property.</returns>
    /// <exception cref="ArgumentException">The subject already has a property named <paramref name="name"/>.</exception>
    /// <remarks>The getter and setter run without the subject's lock unless the caller already holds it, and a read during the getter's own evaluation gets <c>default</c>. See docs/registry.md, Locking and Cycles.</remarks>
    public RegisteredSubjectProperty AddDerivedProperty(string name, 
        Type type,
        Func<IInterceptorSubject, object?>? getValue,
        Action<IInterceptorSubject, object?>? setValue = null,
        params Attribute[] attributes)
    {
        return AddProperty(name, type, getValue, setValue, attributes
            .Concat([new DerivedAttribute()]).ToArray());
    }

    /// <summary>
    /// Adds a dynamic property with backing data to the subject.
    /// </summary>
    /// <param name="name">The name of the property.</param>
    /// <param name="type">The property type.</param>
    /// <param name="getValue">The get method.</param>
    /// <param name="setValue">The set method.</param>
    /// <param name="attributes">The custom attributes.</param>
    /// <returns>The property.</returns>
    /// <exception cref="ArgumentException">The subject already has a property named <paramref name="name"/>.</exception>
    /// <remarks>Without a <see cref="DerivedAttribute"/>, the delegates run under the subject's lock and must access only the backing data; with one, they run without it unless the caller already holds it. See docs/registry.md, Locking and Cycles.</remarks>
    public RegisteredSubjectProperty AddProperty(
        string name,
        Type type,
        Func<IInterceptorSubject, object?>? getValue,
        Action<IInterceptorSubject, object?>? setValue,
        params Attribute[] attributes)
    {
        // The delegates the read and write terminals call under the subject's lock.
        var readValue = getValue;
        var writeValue = setValue;
        if (attributes.Any(attribute => attribute is DerivedAttribute))
        {
            if (getValue is not null)
            {
                // A dynamic getter can read itself through other properties, which would otherwise recurse until the stack overflows.
                var getter = new DerivedGetterReentrancyGuard(name, type, getValue);
                getValue = getter.GetValue;
                readValue = subject => DerivedAccessorLockRelease.GetValue(subject, getter);
            }

            if (setValue is not null)
            {
                writeValue = (subject, value) => DerivedAccessorLockRelease.SetValue(subject, value, setValue);
            }
        }

        return AddPropertiesCore([new SubjectPropertyDefinition(name, type, getValue, readValue, writeValue, attributes)], nameof(name))[0];
    }

    /// <summary>
    /// Adds several dynamic properties at once, which costs one copy of the subject's properties instead of one per property.
    /// </summary>
    /// <param name="definitions">The properties to add.</param>
    /// <returns>The added properties, in the order of <paramref name="definitions"/>.</returns>
    /// <exception cref="ArgumentException">The subject already has a property with the name of a definition, two definitions have the same name, or a definition is an attribute of a property that neither the subject nor <paramref name="definitions"/> has. No property is added then.</exception>
    /// <remarks>When a delegate or a handler throws while a property attaches, the others still attach and the first exception is thrown afterwards. All properties stay added then.</remarks>
    public RegisteredSubjectProperty[] AddProperties(params IReadOnlyList<SubjectPropertyDefinition> definitions)
    {
        return definitions.Count > 0 ? AddPropertiesCore(definitions, nameof(definitions)) : [];
    }

    private RegisteredSubjectProperty[] AddPropertiesCore(IReadOnlyList<SubjectPropertyDefinition> definitions, string parameterName)
    {
        // Under the subject's lock, which Subject.AddProperties re-enters, so two adds of one name cannot both pass the check.
        lock (Subject.SyncRoot)
        {
            ThrowIfNotAddable(definitions, parameterName);

            var metadata = new SubjectPropertyMetadata[definitions.Count];
            for (var i = 0; i < metadata.Length; i++)
            {
                metadata[i] = definitions[i].Metadata;
            }

            Subject.AddProperties(metadata);
        }

        var hasFailed = true;
        try
        {
            var properties = new RegisteredSubjectProperty[definitions.Count];
            for (var i = 0; i < properties.Length; i++)
            {
                var definition = definitions[i];
                properties[i] = new RegisteredSubjectProperty(this, definition.Name, definition.Metadata.Type, definition.Metadata.Attributes);
            }

            lock (_lock)
            {
                // With the final capacity, so that it does not grow.
                var newProperties = new Dictionary<string, RegisteredSubjectProperty>(_properties.Count + properties.Length);
                foreach (var property in _properties.Values)
                {
                    newProperties[property.Name] = property;
                }

                foreach (var property in properties)
                {
                    newProperties[property.Name] = property;
                }

                _properties = newProperties.ToFrozenDictionary();
            }

            AttachAddedProperties(properties, definitions);
            hasFailed = false;
            return properties;
        }
        finally
        {
            // Reported once the properties are attached: outside the lifecycle lock, this recalculates and publishes
            // the derived properties that read the registered properties, which can throw.
            DerivedGraphDependencies.Changed(Subject, hasFailed);
        }
    }

    private void ThrowIfNotAddable(IReadOnlyList<SubjectPropertyDefinition> definitions, string parameterName)
    {
        var existingProperties = Subject.Properties;
        var names = definitions.Count > 1 ? new HashSet<string>(definitions.Count) : null;
        for (var i = 0; i < definitions.Count; i++)
        {
            var name = definitions[i].Name;
            if (existingProperties.ContainsKey(name) || names?.Add(name) == false)
            {
                throw new ArgumentException($"The subject already has a property named '{name}'.", parameterName);
            }
        }

        for (var i = 0; i < definitions.Count; i++)
        {
            if (definitions[i].AttributedPropertyName is { } attributedName &&
                !existingProperties.ContainsKey(attributedName) &&
                names?.Contains(attributedName) != true)
            {
                throw new ArgumentException(
                    $"The subject has no property named '{attributedName}' for the attribute '{definitions[i].Name}'.", parameterName);
            }
        }
    }

    private void AttachAddedProperties(RegisteredSubjectProperty[] properties, IReadOnlyList<SubjectPropertyDefinition> definitions)
    {
        ExceptionDispatchInfo? firstException = null;
        for (var i = 0; i < properties.Length; i++)
        {
            try
            {
                AttachAddedProperty(properties[i], definitions[i].GetValue);
            }
            catch (Exception exception)
            {
                // The properties behind it are registered as well and cannot be added again, so they attach too.
                firstException ??= ExceptionDispatchInfo.Capture(exception);
            }
        }

        firstException?.Throw();
    }

    private void AttachAddedProperty(RegisteredSubjectProperty property, Func<IInterceptorSubject, object?>? getValue)
    {
        Subject.AttachSubjectProperty(property.Reference);

        // Fires a null→value transition for lifecycle tracking of subject-valued initial values.
        if (property.Reference.Metadata.IsDerived)
        {
            // TODO(perf): AttachProperty has already evaluated the getter and seeded LastKnownValue, yet
            // publishing reads it again, and once more for the change notification when one is consumed.
            // For derived-with-setter the write also re-enters RecalculateDerivedProperty, another
            // evaluation. Consider a dedicated lifecycle notification for derived properties.
            property.Reference.PublishInitialDerivedPropertyValue();
        }
        else
        {
            property.Reference.SetPropertyValueWithInterception(getValue?.Invoke(Subject), null, delegate { });
        }
    }
}
