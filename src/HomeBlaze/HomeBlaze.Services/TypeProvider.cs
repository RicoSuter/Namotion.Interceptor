using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace HomeBlaze.Services;

/// <summary>
/// Central provider for types from assemblies. Used by registries for lazy scanning.
/// </summary>
public class TypeProvider
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Type> _typesByFullName = new(StringComparer.Ordinal);

    // Copy-on-write: readers take the current array without a lock, writers publish a replacement.
    // Registration is a short burst at startup while the lookups below run for the life of the process
    // and sit on request paths, so the cost belongs on the write side. Publishing a new array also means
    // a reader that is midway through an enumeration keeps walking the snapshot it started on.
    private Type[] _types = [];

    // Published with _types under _lock, so TryGetType stays lock-free.
    private FrozenDictionary<string, Type> _typesByFullNameSnapshot = FrozenDictionary<string, Type>.Empty;

    /// <summary>
    /// Gets all collected types. Returns the same instance until types are added, so callers can cache
    /// data derived from it per instance.
    /// </summary>
    public IReadOnlyCollection<Type> Types => Volatile.Read(ref _types);

    /// <summary>
    /// Looks up a registered type by its exact full name, without scanning <see cref="Types"/>.
    /// </summary>
    /// <returns><see langword="true"/> when a type with that full name is registered.</returns>
    public bool TryGetType(string fullName, [NotNullWhen(true)] out Type? type)
    {
        return Volatile.Read(ref _typesByFullNameSnapshot).TryGetValue(fullName, out type);
    }

    /// <summary>
    /// Raised on the adding thread after <see cref="Types"/> returns the added types; concurrent adds can raise it
    /// concurrently, so read <see cref="Types"/> instead of assuming which add raised it. Every handler runs; their
    /// exceptions are rethrown together as an <see cref="AggregateException"/>, and the types stay added.
    /// </summary>
    public event EventHandler? TypesChanged;

    /// <summary>
    /// Adds exported types from an assembly. Types already registered, and types whose full name matches
    /// a different type from another assembly, are ignored.
    /// </summary>
    /// <remarks>Each call rebuilds the lookup of all registered types, so add several assemblies with <see cref="AddAssemblies"/>.</remarks>
    public TypeProvider AddAssembly(Assembly assembly)
    {
        AddAssemblies([assembly]);
        return this;
    }

    /// <summary>
    /// Adds exported types from the assemblies and raises <see cref="TypesChanged"/> once when any type was added.
    /// </summary>
    /// <returns>Types skipped because a different type with the same full name is already registered.</returns>
    public IReadOnlyList<Type> AddAssemblies(IEnumerable<Assembly> assemblies)
    {
        return AddTypes(assemblies.SelectMany(GetExportedTypes));
    }

    /// <summary>
    /// Adds types directly and raises <see cref="TypesChanged"/> once when any type was added.
    /// Already registered types are ignored, and types without a full name are skipped.
    /// </summary>
    /// <returns>Types skipped because a different type with the same full name is already registered.</returns>
    public IReadOnlyList<Type> AddTypes(IEnumerable<Type> types)
    {
        var candidateTypes = types as Type[] ?? types.ToArray();
        List<Type>? skippedTypes = null;
        var addedTypes = new List<Type>(candidateTypes.Length);

        lock (_lock)
        {
            foreach (var type in candidateTypes)
            {
                var fullName = type.FullName;
                if (fullName is null)
                {
                    continue;
                }

                if (_typesByFullName.TryGetValue(fullName, out var registeredType))
                {
                    if (registeredType != type)
                    {
                        (skippedTypes ??= []).Add(type);
                    }

                    continue;
                }

                _typesByFullName.Add(fullName, type);
                addedTypes.Add(type);
            }

            if (addedTypes.Count > 0)
            {
                Volatile.Write(ref _typesByFullNameSnapshot, _typesByFullName.ToFrozenDictionary(StringComparer.Ordinal));
                Volatile.Write(ref _types, [.. _types, .. addedTypes]);
            }
        }

        if (addedTypes.Count > 0)
        {
            RaiseTypesChanged();
        }

        return (IReadOnlyList<Type>?)skippedTypes ?? [];
    }

    private static Type[] GetExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type is not null).ToArray()!;
        }
    }

    // Invoked outside the registration lock. Each handler runs even if an earlier one throws, so one
    // misbehaving subscriber cannot leave the others permanently stale on a later retry.
    private void RaiseTypesChanged()
    {
        List<Exception>? exceptions = null;
        foreach (var invocation in TypesChanged?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler)invocation)(this, EventArgs.Empty);
            }
            catch (Exception exception)
            {
                (exceptions ??= []).Add(exception);
            }
        }

        if (exceptions is not null)
        {
            throw new AggregateException(exceptions);
        }
    }
}
