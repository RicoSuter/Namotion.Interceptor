using System.Text.Json.Serialization;
using Coffee;
using Namotion.Interceptor;
using Namotion.Interceptor.Mqtt.Client;
using Namotion.Interceptor.Mqtt.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Validation;

var builder = WebApplication.CreateBuilder(args);

// Short console output so a terminal capture reads well on screen.
builder.Services.Configure<ConsoleLifetimeOptions>(options => options.SuppressStatusMessages = true);
builder.Logging.AddSimpleConsole(options => options.SingleLine = true);

#region DashboardHost
var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithRegistry()
    .WithDataAnnotationValidation();

builder.Services.AddSingleton(context);
builder.Services.AddSingleton(new CoffeeMachine(context));

builder.Services.AddMqttSubjectClientSource(
    services => services.GetRequiredService<CoffeeMachine>(),
    _ => new MqttClientConfiguration
    {
        BrokerHost = "localhost",
        BrokerPort = 5302,
        Mapper = new MqttPathProviderMapper(
            new DefaultPathProvider('/'))
    });
#endregion

// Enum values as names ("Heating") instead of numbers in the REST responses.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

#region WebApis
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApiDocument(document => document.Title = "Coffee Dashboard");
builder.Services
    .AddGraphQLServer()
    .AddInMemorySubscriptions()
    .AddSubjectGraphQL<CoffeeMachine>();

var app = builder.Build();

app.MapSubjectWebApis<CoffeeMachine>("api/machine");
app.UseOpenApi();
app.UseSwaggerUi(settings => settings.DocExpansion = "list");
app.UseWebSockets();
app.MapGraphQL();
#endregion

app.Run();
