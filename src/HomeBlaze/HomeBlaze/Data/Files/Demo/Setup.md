---
title: Demo Setup Guide
navTitle: Demo Setup
---

# Demo Setup Guide

This demo showcases a simple industrial facility monitoring system with 5 motors representing common industrial equipment. It also has a [simulated house with an energy manager](#energy-demo).

## Demo Overview

The demo simulates a small factory with the following equipment (live data):

| Equipment | Current Speed | Target Speed | Temperature | Status |
|-----------|---------------|--------------|-------------|--------|
| **Conveyor Belt** | {{ ../Conveyor/CurrentSpeed }} | {{ ../Conveyor/TargetSpeed }} | {{ ../Conveyor/Temperature }} | {{ ../Conveyor/Status }} |
| **Exhaust Fan** | {{ ../ExhaustFan/CurrentSpeed }} | {{ ../ExhaustFan/TargetSpeed }} | {{ ../ExhaustFan/Temperature }} | {{ ../ExhaustFan/Status }} |
| **Cooling Fan** | {{ ../CoolingFan/CurrentSpeed }} | {{ ../CoolingFan/TargetSpeed }} | {{ ../CoolingFan/Temperature }} | {{ ../CoolingFan/Status }} |
| **Water Pump** | {{ ../WaterPump/CurrentSpeed }} | {{ ../WaterPump/TargetSpeed }} | {{ ../WaterPump/Temperature }} | {{ ../WaterPump/Status }} |
| **Compressor** | {{ ../Compressor/CurrentSpeed }} | {{ ../Compressor/TargetSpeed }} | {{ ../Compressor/Temperature }} | {{ ../Compressor/Status }} |

## Motor Properties

Each motor demonstrates the full range of HomeBlaze features:

### Configuration Properties
These properties are persisted to JSON files and can be edited:
- **Name** - Display name for the motor
- **TargetSpeed** - Target RPM (revolutions per minute)
- **SimulationInterval** - How often the simulation updates

### State Properties
These properties are updated in real-time during simulation:
- **CurrentSpeed** - Current RPM (gradually approaches target)
- **Temperature** - Simulated temperature based on speed and load
- **Status** - Running state (Stopped, Starting, Running, Stopping)
- **IsPowered** - Whether the motor is powered; while off it slows down to 0 and keeps its target speed (Power On and Power Off switch it, Emergency Stop powers it off at once)
- **Mode** - Eco, Normal or Boost, which scales the speed the motor aims at
- **Load** - Mechanical load in percent, which raises the temperature

### Derived Properties
These properties auto-calculate when dependencies change:
- **SpeedDelta** - Difference between the speed the motor aims at (the target scaled by the mode, 0 while not powered) and the current speed
- **IsAtTargetSpeed** - True when within 50 RPM of the speed the motor aims at

## Energy Demo

The demo also has a simulated house with PV, a battery and two chargers, and an energy manager that shows what charging the cars with solar power would save. Nobody needs a PV system to try it out, and nothing real is controlled.

| Subject | Values |
|---------|--------|
| **Simulated house** | PV {{ ../SimulatedHouse/ProductionMeter/MeasuredPower }}, grid {{ ../SimulatedHouse/GridMeter/MeasuredPower }}, battery {{ ../SimulatedHouse/Battery/BatteryLevel }} |
| **Energy manager** | Saving {{ ../EnergyManager/Saving }} in {{ ../EnergyManager/CoveredDays }} days |

- **The house** lives in an endless spring with sunny, changeable and dark days. The same two weeks repeat, so everyone sees about the same numbers. One car is at home during the day and leaves early once in two weeks, the other one is only there from the evening to the morning. Both chargers share one cable of 16 A. The small car comes home with 20 % and reports its charge level every minute, the family car reports it only every 8 hours.
- **The sample history** fills the 14 days before HomeBlaze began to record, so that the energy manager has results a few seconds after the start. It is calculated again at every start. When history has already recorded the last 30 days, there is no room for it, and the results come with the days that the house runs. The samples count for the devices of this house only, so they change nothing in the history of any other device.
- **The prices** in the energy manager are invented.
- **Another energy manager** for real devices needs an installation without this house. It would take the sample days for recorded ones, find no values in them and calculate everything again every minute.

Things to try in the **Browser**:
- Plug in or unplug a car at a charger, pause it, or set its maximum current
- Start a cloud at the house and end it again
- Take a meter or a charger offline. The values of a meter are then unknown. A charger keeps its last values, as a real one that cannot be reached, and its commands fail
- Set **SpeedFactor** of the house to 60, so that a day takes 24 minutes. History still records with the real time, so set it back to 1 for useful results of the energy manager

## File Structure

```
Data/Files/
  Demo/
    Conveyor.json         # 600 RPM conveyor
    ExhaustFan.json      # 1500 RPM exhaust system
    CoolingFan.json      # 1800 RPM HVAC system
    WaterPump.json       # 2400 RPM water circulation
    Compressor.json       # 3000 RPM compressed air
    SimulatedHouse.json  # House with PV, battery and chargers
    EnergyManager.json   # Energy manager of the simulated house
    Setup.md             # This file
```

## Exploring the Demo

### 1. Browse the Object Graph
Navigate to **Browser** to see the live object hierarchy. Each motor appears as a tracked subject with real-time property updates.

### 2. View Motor Details
Click on any motor to see:
- Configuration settings
- Current state values
- Derived calculations
- Property change history (if tracking enabled)

### 3. Edit Configuration
Click the **Edit** button on any motor to modify:
- Target speed (0-3500 RPM recommended)
- Simulation interval (faster = more updates)
- Motor name

Changes save immediately to the JSON file!

### 4. Watch Real-Time Updates
Observe how:
- CurrentSpeed gradually ramps to TargetSpeed
- Temperature increases with speed
- Status transitions (Stopped → Starting → Running)
- Derived properties update automatically

### 5. External File Editing
Try editing a JSON file externally:
```bash
# Edit demo/Conveyor.json and change targetSpeed to 1000
# Watch the UI update automatically via FileSystemWatcher!
```

## Typical Use Cases

### Scenario 1: Speed Adjustment
1. Navigate to the Conveyor Belt motor
2. Click Edit and change TargetSpeed from 600 to 1000
3. Watch CurrentSpeed ramp up over several seconds
4. Observe Temperature increase proportionally

### Scenario 2: System Monitoring
1. Open the Browser view
2. Expand the demo folder
3. See all 5 motors with live state updates
4. Use filters to show only running motors

### Scenario 3: Protocol Exposure (Coming Soon)
Protocol exposure is planned for future releases:
- **OPC UA** - Browse nodes via OPC UA server
- **MQTT** - Subscribe to state changes
- **GraphQL** - Query subjects via GraphQL API

## Adding More Motors

To add a new motor to the demo:

1. Create a new JSON file in the `demo` folder:
```json
{
  "$type": "HomeBlaze.Samples.Motor",
  "name": "My Custom Motor",
  "targetSpeed": 2000,
  "simulationInterval": "00:00:01"
}
```

2. The motor appears in the UI after about a second (file watching)
3. It's automatically tracked and exposed via protocols

## Removing the Demo

To start with a clean slate:
1. Delete the `demo` folder
2. Create your own subject files
3. Add custom subject types by implementing `IInterceptorSubject`

## Next Steps

- Review [Building Custom Subjects](../Docs/development/building-subjects.md) to create your own subject types
- Check out [Architecture](../Docs/architecture/overview.md) to understand the system design
- Explore the source code in `HomeBlaze.Samples/Motor.cs`

---

*The demo data resets to defaults on application restart unless you commit your changes to source control.*

