namespace Namotion.ZWave.CommandClasses;

public sealed partial record MultiChannelCapabilityReport
{
    /// <summary>Gets the command classes the endpoint supports and controls.</summary>
    public ZWaveCommandClassList CommandClasses => ZWaveCommandClassList.Parse(CommandClassList.Span);
}
