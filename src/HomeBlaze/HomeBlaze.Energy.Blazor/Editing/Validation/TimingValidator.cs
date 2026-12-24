using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Checks waiting times.</summary>
internal static class TimingValidator
{
    /// <param name="problems">Takes the problems.</param>
    /// <param name="timing">The waiting times.</param>
    /// <param name="prefix">What the times are for, in front of their name.</param>
    public static void Validate(ProblemList problems, TimingDraft timing, string prefix = "")
    {
        Check(nameof(timing.StartDelay), "Wait before the start", timing.StartDelay);
        Check(nameof(timing.StopDelay), "Wait before a pause", timing.StopDelay);
        Check(nameof(timing.MinimumOnTime), "Charge at least", timing.MinimumOnTime);
        Check(nameof(timing.MinimumOffTime), "Pause at least", timing.MinimumOffTime);
        Check(nameof(timing.ChangeInterval), "Keep the power at least", timing.ChangeInterval);

        void Check(string setting, string label, TimeSpan? value) => problems.Require(
            value is null || (value >= TimeSpan.Zero && value <= TimingConfiguration.MaximumDuration),
            timing, setting, prefix + label, $"Enter 0 to {TimingConfiguration.MaximumDuration.TotalMinutes:0} minutes.");
    }
}
