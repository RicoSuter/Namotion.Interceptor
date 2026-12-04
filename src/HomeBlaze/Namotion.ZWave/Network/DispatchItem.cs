using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>A received frame, or a work item that changes state on the dispatch loop.</summary>
internal readonly record struct DispatchItem(DataFrame Frame, Action? Work, TaskCompletionSource? Completion);
