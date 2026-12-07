using System.Text;

namespace Namotion.Devices.Shelly;

/// <summary>
/// A script that HomeBlaze ships and manages on a Shelly device.
/// </summary>
internal sealed class ShellyScriptDefinition
{
    public static ShellyScriptDefinition PhaseNettedEnergy { get; } = new(
        "HomeBlaze: Phase netted energy",
        "phase netted energy",
        LoadResource("Shelly/phase-netted-energy.js"),
        "// Phase netted energy counters for the Shelly Pro 3EM",
        "Requires a Pro 3EM in the triphase profile (the device has no emdata:0 component)");

    public ShellyScriptDefinition(string name, string description, string code, string handInstalledMarker, string unsupportedMessage)
    {
        var managedHeader = $"// Managed by HomeBlaze ({description}). Changes are overwritten. Turn off the setting in HomeBlaze to remove this script.";

        // Script.GetCode and Script.PutCode work in bytes while the code is chunked and compared as characters, which match only for ASCII.
        if (!Ascii.IsValid(managedHeader))
            throw new ArgumentException("The description of a managed script must be ASCII.", nameof(description));

        var normalizedCode = code.ReplaceLineEndings("\n");
        if (!normalizedCode.EndsWith('\n'))
            normalizedCode += "\n";

        if (!Ascii.IsValid(normalizedCode))
            throw new ArgumentException("The code of a managed script must be ASCII.", nameof(code));

        Name = name;
        ManagedHeader = managedHeader;
        HandInstalledMarker = handInstalledMarker;
        UnsupportedMessage = unsupportedMessage;
        UploadedCode = managedHeader + "\n" + normalizedCode;
    }

    /// <summary>Gets the script name on the device.</summary>
    public string Name { get; }

    /// <summary>
    /// Gets the first line of the uploaded code, which names the definition by the description given to the constructor;
    /// together with <see cref="Name"/> it marks a script as HomeBlaze's.
    /// </summary>
    public string ManagedHeader { get; }

    /// <summary>Gets the code as uploaded: <see cref="ManagedHeader"/>, then the shipped code with LF line endings.</summary>
    public string UploadedCode { get; }

    /// <summary>Gets the start of the first line of a hand-installed copy of the shipped code.</summary>
    public string HandInstalledMarker { get; }

    /// <summary>Gets the message shown when the device does not support this script.</summary>
    public string UnsupportedMessage { get; }

    private static string LoadResource(string logicalName)
    {
        using var stream = typeof(ShellyScriptDefinition).Assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"The embedded resource '{logicalName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
