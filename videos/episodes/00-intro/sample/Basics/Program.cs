using System.Reactive.Concurrency;
using Coffee;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking;

switch (args.FirstOrDefault())
{
    case "tracking":
        RunTracking();
        break;
    case "interceptor":
        RunInterceptor();
        break;
    default:
        Console.WriteLine("Usage: dotnet run -- tracking|interceptor");
        break;
}

static void RunTracking()
{
    #region CreateMachine
    #region Context
    var context = InterceptorSubjectContext
        .Create()
        .WithFullPropertyTracking();
    #endregion

    var machine = new CoffeeMachine(context);
    #endregion

    #region ReplaceWaterTank
    machine.WaterTank = new WaterTank();
    #endregion

    // Subscribes once the boiler is close to its target, so the output starts shortly before it turns hot.
    var simulator = new CoffeeMachineSimulator(machine);
    StepUntil(simulator, () => machine.Boiler.Temperature >= 90.5);

    #region ChangeObservable
    using var subscription = context
        .GetPropertyChangeObservable(ImmediateScheduler.Instance)
        .Subscribe(change =>
        {
            var subject = change.Property.Subject.GetType().Name;
            var name = $"{subject}.{change.Property.Name}";
            var oldValue = change.GetOldValue<object?>();
            var newValue = change.GetNewValue<object?>();
            Console.WriteLine(
                $"{name,-24} {oldValue,13} -> {newValue}");
        });
    #endregion

    StepUntil(simulator, () => machine.IsReady);

    Console.WriteLine("> TargetTemperature = 95");
    #region RaiseTarget
    machine.Boiler.TargetTemperature = 95;
    #endregion

    simulator.Step(TimeSpan.FromMilliseconds(100));
}

static void RunInterceptor()
{
    #region RegisterInterceptor
    var context = InterceptorSubjectContext
        .Create()
        .WithFullPropertyTracking()
        .WithService(() => new LoggingInterceptor());
    #endregion

    var machine = new CoffeeMachine(context);
    var simulator = new CoffeeMachineSimulator(machine);

    // Mutes the log during the warm-up, so it starts shortly before the boiler turns hot.
    var console = Console.Out;
    Console.SetOut(TextWriter.Null);
    StepUntil(simulator, () => machine.Boiler.Temperature >= 90);
    Console.SetOut(console);

    StepUntil(simulator, () => machine.IsReady);
}

// Steps the simulator in fixed increments instead of real time, so every run prints the same values.
static void StepUntil(CoffeeMachineSimulator simulator, Func<bool> condition)
{
    while (!condition())
    {
        simulator.Step(TimeSpan.FromMilliseconds(100));
    }
}
