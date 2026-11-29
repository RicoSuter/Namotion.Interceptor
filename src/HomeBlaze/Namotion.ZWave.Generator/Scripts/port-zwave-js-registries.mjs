// Converts the zwave-js registries (Sensors, Scales, Meters, Notifications) into the JSON tables in
// Namotion.ZWave/Definitions/Registries. Node 22.6 or later runs the TypeScript sources directly.
// Usage: node port-zwave-js-registries.mjs <zwave-js>/packages/core/src/registries <output directory>
import { mkdtempSync, readFileSync, writeFileSync, mkdirSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

const [registries, output] = process.argv.slice(2);
if (!registries || !output) {
  console.error("Usage: node port-zwave-js-registries.mjs <registries directory> <output directory>");
  process.exit(1);
}

// The registries import two helpers from other zwave-js packages; minimal stand-ins keep them loadable on their own.
async function loadRegistries() {
  const work = mkdtempSync(join(tmpdir(), "zwave-registries-"));
  try {
    writeFileSync(join(work, "shared.ts"), "export function num2hex(value: number): string { return '0x' + value.toString(16).padStart(2, '0'); }\n");
    writeFileSync(join(work, "error.ts"), "export class ZWaveError extends Error { code: number; constructor(message: string, code: number) { super(message); this.code = code; } }\nexport const ZWaveErrorCodes = { Argument_Invalid: 0 } as Record<string, number>;\n");
    for (const name of ["Scales", "Sensors", "Meters", "Notifications"]) {
      const source = readFileSync(join(registries, `${name}.ts`), "utf8")
        .replace(/from "@zwave-js\/shared(\/safe)?"/g, 'from "./shared.ts"')
        .replace(/from "\.\.\/error\/ZWaveError\.js"/g, 'from "./error.ts"')
        .replace(/from "\.\/(\w+)\.js"/g, 'from "./$1.ts"')
        .replace(/^const (sensors|namedScales|notifications) =/m, "export const $1 =");
      writeFileSync(join(work, `${name}.ts`), source);
    }

    const load = async name => import(pathToFileURL(join(work, `${name}.ts`)).href);
    const { sensors } = await load("Sensors");
    const { meters } = await load("Meters");
    const { notifications } = await load("Notifications");
    return { sensors, meters, notifications };
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

const entries = record => Object.entries(record).map(([key, value]) => [Number(key), value]).sort((a, b) => a[0] - b[0]);
const scales = group => entries(group).map(([key, scale]) => ({ key, label: scale.label, unit: scale.unit ?? null }));

const { sensors, meters, notifications } = await loadRegistries();

const sensorTypes = entries(sensors).map(([key, sensor]) => ({ key, label: sensor.label, scales: scales(sensor.scales) }));
const meterTypes = entries(meters).map(([key, meter]) => ({ key, name: meter.name, scales: scales(meter.scales) }));
const notificationTypes = entries(notifications).map(([key, notification]) => ({
  key,
  name: notification.name,
  variables: (notification.variables ?? []).map(variable => ({
    name: variable.name,
    idle: variable.idle ?? true,
    states: entries(variable.states).map(([value, state]) => ({ value, label: state.label })),
  })),
  events: entries(notification.events ?? {}).map(([value, event]) => ({ value, label: event.label })),
}));

mkdirSync(output, { recursive: true });
const write = (file, data) => writeFileSync(join(output, file), JSON.stringify(data, null, 2) + "\n");
write("sensor-types.json", sensorTypes);
write("meter-types.json", meterTypes);
write("notification-types.json", notificationTypes);
console.log(`Wrote ${sensorTypes.length} sensor types, ${meterTypes.length} meter types, ${notificationTypes.length} notification types.`);
