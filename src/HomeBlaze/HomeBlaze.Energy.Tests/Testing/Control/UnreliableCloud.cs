namespace HomeBlaze.Energy.Tests.Testing.Control;

/// <summary>The problems of a cloud.</summary>
/// <param name="IsSlow">Whether it always knows the state from 90 s ago.</param>
/// <param name="Repeats">Whether it sometimes shows the last state once more.</param>
/// <param name="Refuses">Whether it refuses to resume a car that is not paused.</param>
/// <param name="Loses">Whether commands sometimes get lost, with or without an error, or take effect later.</param>
internal sealed record UnreliableCloud(bool IsSlow, bool Repeats, bool Refuses, bool Loses);
