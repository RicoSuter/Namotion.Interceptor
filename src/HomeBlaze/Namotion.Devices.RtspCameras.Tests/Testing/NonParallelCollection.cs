namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Tests that no other test may run beside, because they watch something that the whole process shares.</summary>
[CollectionDefinition(nameof(NonParallelCollection), DisableParallelization = true)]
public class NonParallelCollection;
