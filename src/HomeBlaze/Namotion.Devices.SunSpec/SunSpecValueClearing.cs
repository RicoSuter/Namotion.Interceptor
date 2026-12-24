using Namotion.Interceptor;
using Namotion.Interceptor.Modbus;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Devices.SunSpec;

/// <summary>
/// Clears the polled values of a device that delivered no data for longer than its value expiry.
/// </summary>
internal static class SunSpecValueClearing
{
    /// <summary>
    /// Sets every register property of the models of <paramref name="units"/>, their groups and their blocks to
    /// <c>null</c> as <paramref name="source"/>, except string points and the model ID registers. Must not run while a
    /// source polls these subjects.
    /// </summary>
    public static void ClearValues(IEnumerable<SunSpecUnit> units, object source)
    {
        var visited = new HashSet<IInterceptorSubject>();
        foreach (var unit in units)
        {
            foreach (var device in unit.Devices)
            {
                foreach (var model in device.GetModels())
                {
                    Clear(model, source, visited);
                }
            }

            foreach (var block in unit.Blocks.Values)
            {
                Clear(block, source, visited);
            }
        }
    }

    private static void Clear(IInterceptorSubject subject, object source, HashSet<IInterceptorSubject> visited)
    {
        if (!visited.Add(subject) || subject.TryGetRegisteredSubject() is not { } registered)
        {
            return;
        }

        foreach (var property in registered.Properties)
        {
            if (IsCleared(subject, property))
            {
                property.Reference.SetValueFromSource(source, null, null, null);
            }

            foreach (var child in property.Children)
            {
                Clear(child.Subject, source, visited);
            }
        }
    }

    // Strings are identity that titles are built from; the model ID registers are compared by the chain guard and set
    // again by the next discovery.
    private static bool IsCleared(IInterceptorSubject subject, RegisteredSubjectProperty property)
        => property.ReflectionAttributes.OfType<ModbusRegisterAttribute>().FirstOrDefault() is { } attribute &&
           attribute.DataType != ModbusDataType.String &&
           !(subject is ISunSpecModel && property.Name == nameof(ISunSpecModel.ModelIdRegister));
}
