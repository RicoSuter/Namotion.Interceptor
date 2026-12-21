namespace Namotion.Devices.UniFi.Tests.Testing;

internal sealed record RecordedRequest(HttpMethod Method, string Path, string Query);
