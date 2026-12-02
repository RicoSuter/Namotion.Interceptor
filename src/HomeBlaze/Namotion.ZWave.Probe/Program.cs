using Microsoft.Extensions.Logging;
using Namotion.ZWave;
using Namotion.ZWave.Probe;

if (!ZWaveProbeArguments.TryParse(args, out var options, out var trace, out var error))
{
    await Console.Error.WriteLineAsync(error);
    await Console.Error.WriteLineAsync(ZWaveProbeArguments.Usage);
    return 2;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

using var loggerFactory = new ConsoleLoggerFactory(Console.Out, trace ? LogLevel.Trace : LogLevel.Information);
try
{
    await ZWaveProbe.RunAsync(options!, loggerFactory, Console.Out, cancellation.Token);
    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    await Console.Error.WriteLineAsync("Canceled.");
    return 130;
}
catch (ZWaveException exception)
{
    await Console.Error.WriteLineAsync(ConsoleLoggerFactory.Redact(exception.ToString()));
    return 1;
}
