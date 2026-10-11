using Coffee;
using Namotion.Interceptor;
using Namotion.Interceptor.Mqtt.Mapping;
using Namotion.Interceptor.Mqtt.Server;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Validation;

var builder = WebApplication.CreateBuilder(args);

// Short console output so a terminal capture reads well on screen.
builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);
builder.Logging.AddSimpleConsole(options => options.SingleLine = true);

#region MachineHost
var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithRegistry()
    .WithDataAnnotationValidation();

builder.Services.AddSingleton(context);
builder.Services.AddSingleton(new CoffeeMachine(context));
builder.Services.AddHostedService<CoffeeMachineSimulatorService>();

builder.Services.AddMqttSubjectServer(
    services => services.GetRequiredService<CoffeeMachine>(),
    _ => new MqttServerConfiguration
    {
        BrokerPort = 5302,
        Mapper = new MqttPathProviderMapper(
            new DefaultPathProvider('/'))
    });
#endregion

var app = builder.Build();

app.MapGet("/status", (CoffeeMachine machine) => new
{
    machine.Status,
    machine.Boiler.Temperature,
    machine.Boiler.TargetTemperature
});

app.Run();
