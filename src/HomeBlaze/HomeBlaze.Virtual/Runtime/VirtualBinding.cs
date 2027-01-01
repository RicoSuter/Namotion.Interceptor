using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Abstractions.Security;
using HomeBlaze.Services.Display;
using HomeBlaze.Virtual.Model;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>The getter and setter of a binding property.</summary>
internal sealed class VirtualBinding(string path, VirtualDataType dataType, IInterceptorSubject scope, VirtualRuntime runtime)
{
    // The bindings that this thread writes, innermost last. The registry guards only getters, so bindings that point at
    // each other would otherwise write each other until the stack overflows.
    [ThreadStatic]
    private static List<VirtualBinding>? _writing;

    /// <summary>Reads the target, which records it as a dependency. Never throws.</summary>
    public object? Read(IInterceptorSubject subject)
    {
        try
        {
            // Through the permissions, as an expression reads, so that an order of a container names only the children they read.
            var property = VirtualExpression.ResolveProperty(runtime.Resolver, path, scope, runtime.Permissions);
            var value = property is null ? null : runtime.Permissions.GetValue(property);
            // As in an expression, a value that holds a secret member is no value.
            return value is null || SecretValueTypes.HoldsSecret(value) ? null : VirtualValueConverter.ToDataType(value, dataType);
        }
        catch (Exception exception)
        {
            runtime.Logger.LogDebug(exception, "The virtual property binding to {Path} failed to read.", path);
            return null;
        }
    }

    /// <summary>Writes the value to the target, converted to its type.</summary>
    /// <exception cref="InvalidOperationException">
    /// The target is missing, is a configuration property, cannot be written, is not readable with the permissions of the
    /// runtime or belongs to access control, or does not take the value, or the binding writes itself through other bindings.
    /// </exception>
    public void Write(IInterceptorSubject subject, object? value)
    {
        var writing = _writing ??= [];
        if (writing.Contains(this))
        {
            throw new InvalidOperationException($"The binding to {path} writes itself through other bindings.");
        }

        writing.Add(this);
        try
        {
            WriteTarget(value);
        }
        finally
        {
            writing.RemoveAt(writing.Count - 1);
        }
    }

    private void WriteTarget(object? value)
    {
        var target = VirtualExpression.ResolveProperty(runtime.Resolver, path, scope, runtime.Permissions)
            ?? throw new InvalidOperationException($"The path {path} leads to no readable property.");
        if (target.Parent.Subject is IHiddenFromConnectors)
        {
            throw new InvalidOperationException($"The property at {path} belongs to access control, which a binding cannot write.");
        }

        if (target.IsConfigurationProperty())
        {
            throw new InvalidOperationException($"The property at {path} is configuration, which a binding cannot write.");
        }

        if (!VirtualExpression.CanBind(target))
        {
            throw new InvalidOperationException($"The property at {path} cannot be written.");
        }

        if (!VirtualValueConverter.TryConvertToTarget(value, target.Type, out var converted))
        {
            throw new InvalidOperationException($"The value cannot be converted to the type of the property at {path}.");
        }

        target.SetValue(converted);
    }
}
