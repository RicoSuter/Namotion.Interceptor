// HomeBlaze Bluetooth relay: forwards the BTHome broadcasts of Shelly BLU devices to HomeBlaze.
// Each Bluetooth LE broadcast with BTHome service data (UUID fcd2) is emitted unchanged as the event
// "homeblaze_bthome", which HomeBlaze receives over its WebSocket. HomeBlaze decrypts, parses and removes the
// duplicates, so this script does not change for new BLU models. Requires firmware 1.5.0 or newer and Bluetooth on.

let BTHOME_SERVICE = "fcd2";
let EVENT_NAME = "homeblaze_bthome";

// The current Shelly documentation names the scanner functions in lower camel case (start, subscribe, isRunning);
// older firmware and examples use upper camel case, hence the fallback.
function subscribeScanner(callback) {
  if (typeof BLE.Scanner.subscribe === "function") {
    BLE.Scanner.subscribe(callback);
  } else {
    BLE.Scanner.Subscribe(callback);
  }
}

function startScanner(options) {
  if (typeof BLE.Scanner.start === "function") {
    return BLE.Scanner.start(options);
  }
  return BLE.Scanner.Start(options);
}

function startScan() {
  // The scan manager merges the scans of all clients, so this does not depend on the scan of another client.
  let options = startScanner({ duration_ms: BLE.Scanner.INFINITE_SCAN, active: false });
  if (!options) {
    print("[bluetooth-relay] The Bluetooth scan could not start, turn on Bluetooth in the device settings. Stopping.");
    Shelly.call("Script.Stop", { id: Shelly.getCurrentScriptId() });
  }
}

function onScan(event, result) {
  if (event === BLE.Scanner.SCAN_STOP) {
    // Delayed, so a scan that keeps stopping does not restart in a tight loop.
    Timer.set(1000, false, startScan);
    return;
  }

  if (event !== BLE.Scanner.SCAN_RESULT || !result || !result.service_data) {
    return;
  }

  let data = result.service_data[BTHOME_SERVICE];
  if (typeof data !== "string") {
    return;
  }

  Shelly.emitEvent(EVENT_NAME, {
    addr: result.addr,
    rssi: result.rssi,
    name: result.local_name,
    data: btoa(data)
  });
}

subscribeScanner(onScan);
startScan();
