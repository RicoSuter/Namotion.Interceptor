---
title: Example
navTitle: Example
---

# Example

A complete subject, the projects it belongs in and the file that configures it. Part of [Building Custom Subjects](../building-subjects.md).

## Complete Example: Motor

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Samples;

[Category("Samples")]
[Description("Simulated motor with speed control and temperature monitoring")]
[DisplayName("Motor")]
[SubjectIcon("Settings")]
[InterceptorSubject]
public partial class Motor : BackgroundService, IConfigurable, ITitleProvider, IIconProvider
{
    // Configuration (persisted to JSON)

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    [State("Target", Position = 2)]
    [Category("Speed")]
    public partial int TargetSpeed { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Minimum)]
    public partial int TargetSpeed_Minimum { get; set; }

    [PropertyAttribute(nameof(TargetSpeed), KnownAttributes.Maximum)]
    public partial int TargetSpeed_Maximum { get; set; }

    [Configuration]
    public partial TimeSpan SimulationInterval { get; set; }

    // Live state (not persisted)

    [State("Speed", Position = 3)]
    [Category("Speed")]
    public partial int CurrentSpeed { get; set; }

    [State(Unit = StateUnit.DegreeCelsius, Position = 4)]
    public partial double Temperature { get; set; }

    [State(Position = 1)]
    public partial MotorStatus Status { get; set; }

    // Derived properties

    [Derived]
    [State("Delta", Position = 5)]
    [Category("Speed")]
    public int SpeedDelta => TargetSpeed - CurrentSpeed;

    [Derived]
    [State("At Target", Position = 6)]
    [Category("Speed")]
    public bool IsAtTargetSpeed => Math.Abs(SpeedDelta) < 50;

    // Display interfaces

    public string? Title => Name;
    public string? IconName => "Settings";

    // Constructor with defaults

    public Motor()
    {
        Name = string.Empty;
        TargetSpeed = 0;
        TargetSpeed_Minimum = 0;
        TargetSpeed_Maximum = 3000;
        SimulationInterval = TimeSpan.FromSeconds(1);
        Status = MotorStatus.Stopped;
    }

    // Background execution

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Status = MotorStatus.Starting;
        await Task.Delay(500, stoppingToken);
        Status = MotorStatus.Running;

        while (!stoppingToken.IsCancellationRequested)
        {
            // Simulate speed approaching target
            if (CurrentSpeed < TargetSpeed)
                CurrentSpeed = Math.Min(CurrentSpeed + 50, TargetSpeed);
            else if (CurrentSpeed > TargetSpeed)
                CurrentSpeed = Math.Max(CurrentSpeed - 50, TargetSpeed);

            // Simulate temperature based on speed
            Temperature = 25.0 + (CurrentSpeed / 1000.0 * 20.0);

            await Task.Delay(SimulationInterval, stoppingToken);
        }

        Status = MotorStatus.Stopped;
    }

    // Configuration lifecycle

    public Task ApplyConfigurationAsync(CancellationToken ct = default)
    {
        // React to configuration changes if needed
        return Task.CompletedTask;
    }
}

public enum MotorStatus
{
    Stopped,
    Starting,
    Running,
    Stopping,
    Error
}
```

## Project Structure

**Recommended:** Separate subject implementation from UI components into different projects.

```
MyModule/
+-- MyModule/                    # Subject implementations (no UI)
+-- MyModule.HomeBlaze/          # Blazor components for subjects
```

The names of the projects of HomeBlaze itself are described in [Project Structure](../../architecture/project-structure.md#naming).

### Subject Project (No UI)

The subject project should only depend on `Namotion.Interceptor` and the abstraction packages it needs, such as `HomeBlaze.Abstractions` (see [Abstraction Libraries](modeling.md#abstraction-libraries)):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <!-- For BackgroundService and the Add... extension -->
    <PackageReference Include="Microsoft.Extensions.DependencyInjection.Abstractions" />
    <PackageReference Include="Microsoft.Extensions.Hosting.Abstractions" />
  </ItemGroup>
  <ItemGroup>
    <!-- Core interception -->
    <ProjectReference Include="..\..\Namotion.Interceptor\Namotion.Interceptor.csproj" />
    <ProjectReference Include="..\..\Namotion.Interceptor.Generator\Namotion.Interceptor.Generator.csproj"
                      OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
    <!-- For [PropertyAttribute], and for AddHostedSubject -->
    <ProjectReference Include="..\..\Namotion.Interceptor.Registry\Namotion.Interceptor.Registry.csproj" />
    <ProjectReference Include="..\..\Namotion.Interceptor.Hosting\Namotion.Interceptor.Hosting.csproj" />
    <!-- HomeBlaze integration: [Configuration], [State], ITitleProvider, etc. -->
    <ProjectReference Include="..\HomeBlaze.Abstractions\HomeBlaze.Abstractions.csproj" />
  </ItemGroup>
</Project>
```

The paths are those of a project in `src/HomeBlaze`. The target framework and the package versions are set for the whole repository.

The `Add...` extension registers a subject in any .NET host, which also starts it:

```csharp
public static class MotorServiceCollectionExtensions
{
    public static IServiceCollection AddMotor(
        this IServiceCollection services,
        Action<Motor>? configure = null,
        Func<IServiceProvider, IInterceptorSubjectContext?>? contextResolver = null)
        => services.AddHostedSubject(configure, contextResolver);
}
```

**Why separate?**
- Subject libraries must work in a plain .NET host without HomeBlaze, registered through their `Add...` service collection extension, for headless scenarios (APIs, console apps, background services)
- No dependency on Blazor, MudBlazor, or any UI framework
- Easier testing without UI dependencies
- Cleaner dependency graph

### UI Project (Blazor Components)

Create a separate project for Blazor components that visualize or edit your subjects:

```xml
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <ItemGroup>
    <PackageReference Include="MudBlazor" />
    <PackageReference Include="Microsoft.AspNetCore.Components.Web" />
  </ItemGroup>
  <ItemGroup>
    <!-- Your subject project -->
    <ProjectReference Include="..\MyModule\MyModule.csproj" />
    <!-- Contracts of the HomeBlaze UI -->
    <ProjectReference Include="..\HomeBlaze.Components.Abstractions\HomeBlaze.Components.Abstractions.csproj" />
  </ItemGroup>
</Project>
```

Components such as `SubjectPathField` are in `HomeBlaze.Components`, which only the UI projects of HomeBlaze itself reference. A small complete pair of projects is in [Sample Plugins](../../architecture/design/plugins.md#sample-plugins).

## JSON Configuration File

Subjects are configured via JSON files. The Motor would be saved as:

```json
{
  "$type": "HomeBlaze.Samples.Motor",
  "name": "Pump Motor",
  "targetSpeed": 1500,
  "simulationInterval": "00:00:01"
}
```

Only `[Configuration]` properties are persisted, with their names in camelCase. The loader ignores any other key, also one in another case. `$type` names the type to create. See [Configurable Subject Serialization](../configurable-subject.md).

## Test Project

A device library has a test project `Namotion.Devices.{Name}.Tests`. The existing ones cover, as far as their device has it: parsing and mapping of the answers of the device, the client against a fake HTTP handler or a server on loopback, connecting, polling and reconnecting with a `TimeProvider` that the test advances, operations and when they are enabled, subject discovery, the `Add...` extension, and a snapshot of the public API (`VerifyChecksTests`). A test against a real device, and a slow one such as the Modbus server tests of Luxtronik and SunSpec, has the category `Integration`.

## Documentation Page

A device library has a page `Docs/devices/{Name}.md` for the people who set the device up, with `title` and `icon` in its front matter, and a line in the "Devices" list of [home.md](../../home.md). The existing pages cover, as far as it applies, the supported devices, discovery, the configuration properties, the state and operations, the implemented interfaces and a JSON configuration example.
