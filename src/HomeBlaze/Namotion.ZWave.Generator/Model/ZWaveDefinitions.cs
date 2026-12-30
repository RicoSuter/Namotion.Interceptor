using System.Xml.Linq;

namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// Loads the embedded definitions.
/// </summary>
internal static class ZWaveDefinitions
{
    public static IReadOnlyList<CommandClassModel> LoadCommandClasses()
    {
        using var stream = typeof(ZWaveDefinitions).Assembly.GetManifestResourceStream("ZWave/zwave.xml")
            ?? throw new InvalidOperationException("The embedded zwave.xml is missing.");
        return ZWaveXmlReader.Read(XDocument.Load(stream), ZWaveGeneratorOverrides.Load());
    }
}
