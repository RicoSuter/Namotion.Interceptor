# HomeBlaze

HomeBlaze turns your home, or anything else with devices and data, into one live model that you and your AI can read and build on. It is open source, runs on your own hardware and keeps its settings and pages as plain files in a folder you own.

The model is made of live objects. A lamp, a heat pump, a page, an automation and an AI agent are all the same kind of object, with values you can watch and actions you can run. Nothing in it assumes a house: the sample data in this repository is mostly motors, pumps and fans.

HomeBlaze is in active development, and things can change between versions.

## What you can do with it

- **See everything in one place.** Browse your devices, watch their values change and operate them from the web interface.
- **Write your own pages.** A page is a Markdown file with live values, charts and controls in it. The page that shows the temperature of the boiler can also explain how to bleed the radiators, so your dashboard and your wiki are the same thing.
- **Look back.** Values are recorded, and you can put their history on any page as a chart.
- **Let it act for you.** Automations react to values and events. A dry run shows what a rule would do before you switch it on.
- **Decide who may do what.** Everybody signs in, and roles say what people, agents and automations may read, change and run.
- **Work with AI.** Built-in agents watch what you ask them to, answer questions and keep notes. They run on a Claude subscription, an API key or a model on your own machine. Any other agent can connect over the Model Context Protocol (MCP). All of them only read until you give them a role that allows more. Then they can operate devices and write pages too.

This is a complete page:

~~~~markdown
# Garden

The rain barrel is {{ /Devices/RainBarrel/Level }} full.

:: HomeBlaze.History.Components.HistoryChart Range=7d
::: Series Path=/Devices/RainBarrel/Level Label="Level"
::
~~~~

## Try it

### With Docker

Copy [docker-compose.yml](docker-compose.yml) into an empty folder, set your time zone in it and start it there. Until the first release is published, also change the image tag from `latest` to `edge`:

```bash
docker compose up -d
```

Open http://localhost:8080 and sign in as `admin` with an empty password, then set one right away. You start with a welcome page and the documentation, ready to add your first device. Everything you add is stored in the `data` folder next to the compose file.

### From source

You need the .NET 10 SDK. Clone the repository and run this in the folder of this README:

```bash
dotnet run --project HomeBlaze
```

Open http://localhost:5192. This starts with sample motors, pages and an automation to play with, so it is the quickest way to look around without a device. Started this way, it signs everybody in as `admin`, which is meant for development only.

The [installation guide](HomeBlaze/Data/Files/Docs/administration/installation.md) covers the first sign-in, the image tags, updates, backups and hardware access.

## Add a device

**It is supported already.** Open **Browser** in HomeBlaze, select a folder, choose **Create** and pick the type. The Discover page of that dialog lists devices it finds on your network, which needs host networking when you use Docker. The [device pages](HomeBlaze/Data/Files/Docs/home.md#devices) say what each one needs.

**It answers JSON over HTTP, or speaks OPC UA.** You can connect it without writing code, with an [HTTP subject](HomeBlaze/Data/Files/Docs/administration/http-subjects.md) or the [OPC UA client](HomeBlaze/Data/Files/Docs/administration/opc-ua.md).

**It needs code.** One C# class is enough for a device. We call its objects subjects:

```csharp
[InterceptorSubject]
public partial class RainBarrel : BackgroundService, IConfigurable
{
    [Configuration]
    public partial string? Address { get; set; }

    [State(Unit = StateUnit.Percent)]
    public partial decimal? Level { get; set; }

    [Derived, State]
    public bool? IsLow => Level is { } level ? level < 0.2m : null;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Level = await ReadLevelAsync(Address, stoppingToken);
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
```

`ReadLevelAsync` is the part you write: it asks the device. HomeBlaze does the rest. The address gets a field in the edit form and is saved to a file, and the level can be used by pages, history, automations and agents at once.

To add your own:

1. Read [Building Subjects](HomeBlaze/Data/Files/Docs/development/building-subjects.md), which goes from a minimal class to custom widgets.
2. Look at a small integration, such as [myStrom](Namotion.Devices.MyStrom) and its [widget and edit form](Namotion.Devices.MyStrom.HomeBlaze).
3. Pack it as a NuGet package and add it to your installation as a plugin. [Working in a Fork](HomeBlaze/Data/Files/Docs/development/contributing.md) describes this, and how to share it or contribute it to HomeBlaze.

## Feedback and contributing

Tell us what you tried, what confused you and which device you miss. [Open an issue](https://github.com/RicoSuter/Namotion.Interceptor/issues) for bugs, questions and ideas. A report from a first attempt helps us a lot, also when it is only about the documentation.

[Contributing](../../CONTRIBUTING.md) says which changes can go straight into a pull request and which ones start with an issue. A new device runs as a plugin first.

## Learn more

- [Concepts](HomeBlaze/Data/Files/Docs/concepts.md): the ideas behind HomeBlaze in five minutes
- [Markdown pages](HomeBlaze/Data/Files/Docs/administration/pages.md) and [widgets](HomeBlaze/Data/Files/Docs/administration/widgets/overview.md): build your own pages
- [Automations](HomeBlaze/Data/Files/Docs/administration/automation.md): rules, states and dry runs
- [Authorization](HomeBlaze/Data/Files/Docs/administration/authorization.md): signing in, users and roles
- [AI agents](HomeBlaze/Data/Files/Docs/administration/ai-agents.md): built-in agents and what they may do
- [Configuration](HomeBlaze/Data/Files/Docs/administration/configuration.md#mcpserver): connect an external agent over MCP
- [Architecture](HomeBlaze/Data/Files/Docs/architecture/overview.md) and [implementation state](HomeBlaze/Data/Files/Docs/architecture/state.md): the target design and what exists today
- [All documentation](HomeBlaze/Data/Files/Docs/home.md)

HomeBlaze is built on [Namotion.Interceptor](https://github.com/RicoSuter/Namotion.Interceptor), a .NET library for object models that notice their own changes. Both are available under the MIT license.
