using HomeBlaze.AI;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authentication;
using HomeBlaze.Authentication.Components;
using HomeBlaze.Automation;
using HomeBlaze.Cameras.Components;
using HomeBlaze.Cameras.Components.Streaming;
using HomeBlaze.Components;
using HomeBlaze.Components.Operations;
using HomeBlaze.History.Components;
using HomeBlaze.History.InMemory.Components;
using HomeBlaze.History.Mcp;
using HomeBlaze.History.Sqlite.Components;
using HomeBlaze.Host;
using HomeBlaze.Host.Components.Diagnostics;
using HomeBlaze.Samples;
using HomeBlaze.OpcUa;
using HomeBlaze.OpcUa.Components;
using HomeBlaze.Plugins;
using HomeBlaze.Plugins.StaticAssets;
using HomeBlaze.Services;
using HomeBlaze.Services.Diagnostics;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Components;
using HomeBlaze.Storage.Components.Files;
using Namotion.Devices.Gpio;
using Namotion.Devices.Gpio.HomeBlaze;
using Namotion.Devices.MyStrom;
using Namotion.Devices.MyStrom.HomeBlaze;
using Namotion.Devices.Nuki;
using Namotion.Devices.Nuki.HomeBlaze;
using Namotion.Devices.Nut;
using Namotion.Devices.Nut.HomeBlaze;
using Namotion.Services.Pushover;
using Namotion.Services.Pushover.HomeBlaze;
using Namotion.Devices.Shelly;
using Namotion.Devices.Shelly.HomeBlaze;
using Namotion.Devices.Sonos;
using Namotion.Devices.Sonos.HomeBlaze;
using Namotion.Devices.RtspCameras;
using Namotion.Devices.RtspCameras.HomeBlaze;
using Namotion.Devices.FritzBox;
using Namotion.Devices.FritzBox.HomeBlaze;
using Namotion.Devices.UniFi;
using Namotion.Devices.UniFi.HomeBlaze;
using Namotion.Devices.SunSpec;
using Namotion.Devices.SunSpec.HomeBlaze;
using Namotion.Devices.Wallbox;
using Namotion.Devices.Wallbox.HomeBlaze;
using Namotion.Devices.Tesla;
using Namotion.Devices.Tesla.HomeBlaze;
using Namotion.Devices.Hyundai;
using Namotion.Devices.Hyundai.HomeBlaze;
using Namotion.Devices.Ecowitt;
using Namotion.Devices.Ecowitt.HomeBlaze;
using Namotion.Devices.Luxtronik;
using Namotion.Devices.Luxtronik.HomeBlaze;
using Namotion.Devices.Philips.Hue;
using Namotion.Devices.Philips.Hue.HomeBlaze;
using Namotion.Devices.ZWave;
using Namotion.Devices.ZWave.HomeBlaze;
using Toolbelt.Blazor.Extensions.DependencyInjection;

var configurationArguments = AuthenticationServiceProviderExtensions.RemoveResetAdminSwitch(args, out var isResetAdminRequested);
var builder = WebApplication.CreateBuilder(configurationArguments);
builder.AddServiceDefaults();

// Add all HomeBlaze services (cascades: Host -> Host.Services -> Services)
// This registers the singleton IInterceptorSubjectContext with HostedServiceHandler
builder.Services.AddHomeBlazeHost();
builder.Services.AddHomeBlazeStorage();

// Plugin providers in the subject tree add the static files of their plugins, which the page head and the plugin endpoint read.
builder.Services.AddSingleton<PluginStaticAssets>();

// Seeding runs before anything reads the data directory.
var rootConfigurationPath = HomeBlazePaths.GetRootConfigurationPath(builder.Configuration);
var seedDirectory = builder.Configuration[HomeBlazePaths.SeedDirectoryKey];
var seededFileCount = DataDirectorySeeder.SeedIfMissing(rootConfigurationPath, seedDirectory);

builder.Services.AddHomeBlazeDataProtection(builder.Configuration);
builder.Services.AddHomeBlazeAuthentication(builder.Configuration);
builder.Services.AddHomeBlazeWebAuthentication();
builder.Services.AddMethodParameterEditor<HomeBlaze.Authorization.Components.RoleNamesParameterEditor>(
    HomeBlaze.Authorization.AuthorizationParameterEditors.RoleNames);
builder.Services.Configure<HomeBlazeHostOptions>(options =>
{
    options.AppBarEndComponents.Add(typeof(UserMenu));
    options.BannerComponents.Add(typeof(AuthenticationBanners));
});

builder.Services.AddHotKeys2();
builder.Services.AddScoped<HomeBlaze.Components.Pages.PageEditModeChoice>();

// The history package contributes its own tool; the AI package knows nothing about it. Registered once so
// both the external MCP server and the built-in agents get it.
builder.Services.AddHomeBlazeMcpToolProvider(context => new HistoryMcpToolProvider(
    context.RootSubjectProvider,
    context.Configuration,
    context.Services.GetRequiredService<ILoggerFactory>().CreateLogger<HistoryMcpToolProvider>()));
builder.Services.AddHomeBlazeAgents();
builder.Services.AddHomeBlazeAutomation();

// The external MCP server at /mcp (default: off, enabled in Development), closed until the MCP user has a key. The
// built-in agents do not use it.
var mcpEnabled = builder.Configuration.GetValue("McpServer:Enabled", false);
if (mcpEnabled)
{
    builder.Services.AddMcpServer()
        .WithHttpTransport(options => options.Stateless = true)
        .WithHomeBlazeMcpTools();
}

// Add services to the container.
builder.Services.AddHomeBlazeHttpClients();

builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

if (seededFileCount > 0)
{
    app.Logger.LogInformation("Seeded the data directory with {Count} default files.", seededFileCount);
}

// Resets the administrator and exits without starting the host, so that it can run while no one can sign in.
if (isResetAdminRequested)
{
    Environment.ExitCode = await app.Services.ResetAdminAsync() ? 0 : 1;
    return;
}

if (!string.IsNullOrEmpty(app.Configuration["PluginConfigurationPath"]))
{
    app.Logger.LogWarning(
        "The setting PluginConfigurationPath is no longer used, so the plugins of that file are not loaded. Move the file into the Files folder of the data folder, set its \"$type\" to HomeBlaze.Plugins.NuGetPluginProvider, follow \"Upgrading from the Plugin Manager\" in the plugin documentation and remove the setting.");
}

// Replaced on every start, unlike the seeded files, so the documentation always matches the running version.
// It must stay before app.Run, which starts the storage file watcher. Outdated documentation must not keep
// the application down, so a failure is only logged.
try
{
    var replacedFileCount = DataDirectorySeeder.ReplaceDocumentation(rootConfigurationPath, seedDirectory);
    if (replacedFileCount > 0)
    {
        app.Logger.LogInformation("Replaced the documentation with {Count} files from the seed directory.", replacedFileCount);
    }
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    app.Logger.LogWarning(exception, "Could not replace the documentation from the seed directory. It may be outdated or incomplete until the next start.");
}

// Configure TypeProvider with application-specific assemblies
// This must happen before any service that depends on TypeProvider is used
// One call, because each call rebuilds the lookup of all registered types.
var typeProvider = app.Services.GetRequiredService<TypeProvider>();
LogSkippedTypes(typeProvider.AddAssemblies(
[
    typeof(HostSystem).Assembly,                  // HomeBlaze.Services
    typeof(HostSystemPage).Assembly,              // HomeBlaze.Host
    typeof(FluentStorageContainer).Assembly,      // HomeBlaze.Storage
    typeof(MarkdownFilePageComponent).Assembly,   // HomeBlaze.Storage.Components
    typeof(Widget).Assembly,                      // HomeBlaze.Components
    typeof(Motor).Assembly,                       // HomeBlaze.Samples
    typeof(OpcUaServer).Assembly,                 // HomeBlaze.OpcUa
    typeof(OpcUaServerEditComponent).Assembly,    // HomeBlaze.OpcUa.Components
    typeof(GpioSubject).Assembly,
    typeof(GpioSubjectEditComponent).Assembly,
    typeof(HueBridge).Assembly,
    typeof(HueBridgeSetupComponent).Assembly,
    typeof(MyStromSwitch).Assembly,
    typeof(MyStromSwitchWidget).Assembly,
    typeof(NukiBridge).Assembly,
    typeof(NukiBridgeWidget).Assembly,
    typeof(NutServer).Assembly,
    typeof(NutServerWidget).Assembly,
    typeof(PushoverService).Assembly,
    typeof(PushoverServiceWidget).Assembly,
    typeof(ShellyDevice).Assembly,
    typeof(ShellyDeviceWidget).Assembly,
    typeof(SunSpecDevice).Assembly,
    typeof(SunSpecDeviceWidget).Assembly,
    typeof(WallboxCharger).Assembly,
    typeof(WallboxChargerWidget).Assembly,
    typeof(TeslaAccount).Assembly,
    typeof(TeslaAccountWidget).Assembly,
    typeof(BluelinkAccount).Assembly,
    typeof(BluelinkAccountWidget).Assembly,
    typeof(EcowittGateway).Assembly,
    typeof(EcowittGatewayWidget).Assembly,
    typeof(HomeBlaze.History.InMemory.InMemoryHistoryStoreSubject).Assembly,   // HomeBlaze.History.InMemory
    typeof(InMemoryHistoryStoreEditComponent).Assembly,                        // HomeBlaze.History.InMemory.Components
    typeof(HomeBlaze.History.Sqlite.SqliteHistoryStoreSubject).Assembly,       // HomeBlaze.History.Sqlite
    typeof(SqliteHistoryStoreEditComponent).Assembly,                          // HomeBlaze.History.Sqlite.Components
    typeof(HistoryChart).Assembly,                                             // HomeBlaze.History.Components
    typeof(CameraTile).Assembly,                                               // HomeBlaze.Cameras.Components
    typeof(HomeBlaze.Installation.HomeBlazeInstallation).Assembly,             // HomeBlaze.Installation
    typeof(HomeBlaze.Installation.Components.InstallationWidget).Assembly,         // HomeBlaze.Installation.Components
    typeof(LuxtronikHeatPump).Assembly,                                        // Namotion.Devices.Luxtronik
    typeof(LuxtronikHeatPumpWidget).Assembly,                                  // Namotion.Devices.Luxtronik.HomeBlaze
    typeof(SonosSystem).Assembly,                                              // Namotion.Devices.Sonos
    typeof(SonosSystemWidget).Assembly,                                        // Namotion.Devices.Sonos.HomeBlaze
    typeof(RtspCamera).Assembly,                                               // Namotion.Devices.RtspCameras
    typeof(RtspCameraEditComponent).Assembly,                                  // Namotion.Devices.RtspCameras.HomeBlaze
    typeof(FritzBox).Assembly,                                                 // Namotion.Devices.FritzBox
    typeof(FritzBoxWidget).Assembly,                                           // Namotion.Devices.FritzBox.HomeBlaze
    typeof(UniFiConsole).Assembly,                                             // Namotion.Devices.UniFi
    typeof(UniFiConsoleSetupComponent).Assembly,                               // Namotion.Devices.UniFi.HomeBlaze
    typeof(ZWaveHub).Assembly,                                                 // Namotion.Devices.ZWave
    typeof(ZWaveHubWidget).Assembly,                                           // Namotion.Devices.ZWave.HomeBlaze
    typeof(HomeBlaze.Automation.Automation).Assembly,                          // HomeBlaze.Automation
    typeof(HomeBlaze.Automation.Components.AutomationPage).Assembly,               // HomeBlaze.Automation.Components
    typeof(HomeBlaze.Virtual.VirtualSubject).Assembly,                             // HomeBlaze.Virtual
    typeof(HomeBlaze.Virtual.Components.VirtualSubjectEditComponent).Assembly,         // HomeBlaze.Virtual.Components
    typeof(LlmAgent).Assembly,                                                     // HomeBlaze.AI
    typeof(HomeBlaze.AI.ClaudeCli.ClaudeCliProvider).Assembly,                     // HomeBlaze.AI.ClaudeCli
    typeof(HomeBlaze.AI.ClaudeCli.Components.ClaudeCliProviderEditComponent).Assembly, // HomeBlaze.AI.ClaudeCli.Components
    typeof(HomeBlaze.AI.Anthropic.AnthropicProvider).Assembly,                     // HomeBlaze.AI.Anthropic
    typeof(HomeBlaze.AI.Anthropic.Components.AnthropicProviderEditComponent).Assembly, // HomeBlaze.AI.Anthropic.Components
    typeof(HomeBlaze.AI.OpenAi.OpenAiProvider).Assembly,                           // HomeBlaze.AI.OpenAi
    typeof(HomeBlaze.AI.OpenAi.Components.OpenAiProviderEditComponent).Assembly,       // HomeBlaze.AI.OpenAi.Components
    typeof(HomeBlaze.AI.Components.AgentPage).Assembly,                                // HomeBlaze.AI.Components
    typeof(HomeBlaze.Authorization.Role).Assembly,                                 // HomeBlaze.Authorization
    typeof(HomeBlaze.Authorization.Components.RoleSelector).Assembly,                  // HomeBlaze.Authorization.Components
    typeof(UserStore).Assembly,                                                    // HomeBlaze.Authentication
    typeof(AuthenticationWebExtensions).Assembly,                                  // HomeBlaze.Authentication.Components
    typeof(NuGetPluginProvider).Assembly,                                          // HomeBlaze.Plugins
]));

// Configure the HTTP request pipeline.
app.UseHomeBlazeForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}

// The external MCP server endpoint, if enabled, is not signed in with the session cookie: the key of the MCP user guards
// it, and the policy of that user's roles decides what its tools may do.
app.UseHomeBlazeWebAuthentication(mcpEnabled ? "/mcp" : null);
app.UseWebSockets();
app.UseAntiforgery();

if (mcpEnabled)
{
    app.MapMcp("/mcp").AllowAnonymous();
}

app.MapDefaultEndpoints();
app.MapStaticAssets().AllowAnonymous();
// Keeps the fallback policy: only the app behind the account gate loads files of plugins.
app.MapPluginStaticAssets();
app.MapHomeBlazeAccountEndpoints();
app.MapStorageFiles();
app.MapCameraStreams();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .WithHomeBlazeAccountGate();

app.Run();

void LogSkippedTypes(IReadOnlyList<Type> skippedTypes)
{
    foreach (var skippedType in skippedTypes)
    {
        app.Logger.LogWarning(
            "The type {Type} of {Assembly} is not registered because a type with the same full name already is.",
            skippedType.FullName, skippedType.Assembly.GetName().Name);
    }
}
