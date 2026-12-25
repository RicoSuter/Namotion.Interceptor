using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Namotion.NuGet.Plugins.Loading;

/// <summary>
/// Finds the type and member references of a loaded assembly that do not resolve against the
/// assemblies its load context binds them to.
/// </summary>
internal static class PluginReferenceVerifier
{
    private const int MaximumReportedMessages = 20;

    /// <summary>
    /// Loads every type of the assembly and resolves every type and member reference in its metadata.
    /// </summary>
    /// <param name="assembly">The assembly to verify; it must have been loaded from a file.</param>
    /// <returns>One distinct message per type or member that does not resolve, empty when everything resolves.</returns>
    /// <exception cref="ArgumentException">The assembly has no file location.</exception>
    public static IReadOnlyList<string> Verify(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var location = assembly.Location;
        if (string.IsNullOrEmpty(location))
        {
            throw new ArgumentException(
                $"The assembly '{assembly.FullName}' has no file location; only assemblies loaded from a file can be verified.",
                nameof(assembly));
        }

        var messages = new List<string>();
        var seenMessages = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            foreach (var loaderException in exception.LoaderExceptions)
            {
                if (loaderException is not null)
                {
                    Add(loaderException.Message, messages, seenMessages);
                }
            }
        }

        var module = assembly.ManifestModule;
        using var stream = File.OpenRead(location);
        using var peReader = new PEReader(stream);
        var metadataReader = peReader.GetMetadataReader();

        foreach (var handle in metadataReader.TypeReferences)
        {
            try
            {
                module.ResolveType(MetadataTokens.GetToken(handle));
            }
            catch (Exception exception) when (IsUnresolvedReference(exception))
            {
                Add(exception.Message, messages, seenMessages);
            }
            catch (ArgumentException)
            {
                // The reference needs a generic context to resolve, which the verifier does not have.
            }
        }

        foreach (var handle in metadataReader.MemberReferences)
        {
            try
            {
                module.ResolveMember(MetadataTokens.GetToken(handle));
            }
            catch (Exception exception) when (IsUnresolvedReference(exception))
            {
                Add(exception.Message, messages, seenMessages);
            }
            catch (ArgumentException)
            {
                // The reference needs a generic context to resolve, which the verifier does not have.
            }
        }

        return messages;
    }

    /// <summary>
    /// Creates the failure reason of a plugin from the messages of its unresolved references, listing at most 20 of them.
    /// </summary>
    public static string CreateFailureReason(IReadOnlyList<string> messages)
    {
        var reason = "References of the plugin do not resolve: " + string.Join("; ", messages.Take(MaximumReportedMessages));
        return messages.Count > MaximumReportedMessages
            ? $"{reason} and {messages.Count - MaximumReportedMessages} more"
            : reason;
    }

    private static bool IsUnresolvedReference(Exception exception) =>
        exception is TypeLoadException
            or MissingMemberException
            or FileNotFoundException
            or FileLoadException
            or BadImageFormatException;

    private static void Add(string message, List<string> messages, HashSet<string> seenMessages)
    {
        // Some loader messages end with a line break, which would split the joined failure reason.
        message = message.Trim();
        if (seenMessages.Add(message))
        {
            messages.Add(message);
        }
    }
}
