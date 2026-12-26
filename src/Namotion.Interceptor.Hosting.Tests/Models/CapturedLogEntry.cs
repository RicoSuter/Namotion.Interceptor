using Microsoft.Extensions.Logging;

namespace Namotion.Interceptor.Hosting.Tests.Models;

public sealed record CapturedLogEntry(LogLevel Level, Exception? Exception);
