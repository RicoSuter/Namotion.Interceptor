using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor;
using Namotion.Interceptor.Connectors.Mapping;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.OpcUa;

/// <summary>
/// Maps a property with the inner mapper unless it is a member of an <see cref="IHiddenFromConnectors"/> subject or its
/// declared type holds such subjects, whatever the inner mapper says.
/// </summary>
internal sealed class HiddenSubjectsOpcUaMapper : IReversePropertyMapper<OpcUaPropertyMapping, OpcUaLookupKey>
{
    private readonly IReversePropertyMapper<OpcUaPropertyMapping, OpcUaLookupKey> _innerMapper;

    public HiddenSubjectsOpcUaMapper(IReversePropertyMapper<OpcUaPropertyMapping, OpcUaLookupKey> innerMapper)
    {
        _innerMapper = innerMapper;
    }

    /// <summary>
    /// Creates the mapper of the OPC UA server: the [State] path provider and the OPC UA attributes, without the hidden
    /// subjects.
    /// </summary>
    public static HiddenSubjectsOpcUaMapper CreateServerMapper() =>
        new(new OpcUaCompositeMapper(
            new OpcUaPathProviderMapper(new StateAttributeOpcUaPathProvider()),
            new OpcUaAttributeMapper()));

    /// <inheritdoc />
    public long Version => _innerMapper.Version;

    /// <inheritdoc />
    public bool TryGetMapping(
        RegisteredSubjectProperty property,
        IInterceptorSubject rootSubject,
        [NotNullWhen(true)] out OpcUaPropertyMapping? mapping)
    {
        if (HiddenSubjects.IsHidden(property))
        {
            mapping = null;
            return false;
        }

        return _innerMapper.TryGetMapping(property, rootSubject, out mapping);
    }

    /// <inheritdoc />
    public async ValueTask<RegisteredSubjectProperty?> TryGetPropertyAsync(
        OpcUaLookupKey key,
        RegisteredSubject subject,
        CancellationToken cancellationToken)
    {
        var property = await _innerMapper.TryGetPropertyAsync(key, subject, cancellationToken).ConfigureAwait(false);
        return property is not null && HiddenSubjects.IsHidden(property) ? null : property;
    }
}
