"""Iconoclast's bridge to iPhones, run with the Python that has pymobiledevice3 installed.

    python ios_bridge.py devices
    python ios_bridge.py overview <udid>
    python ios_bridge.py apps <udid>
    python ios_bridge.py crashes <udid>

Prints one JSON document on stdout: the result, or {"error": kind, "message": text}. Only
the fields Iconoclast shows are passed on. An app's full Info.plist, which pymobiledevice3's own
CLI prints, carries its developers' API keys and secrets, so apps are asked for named attributes.
Output is ASCII-escaped JSON, so the Windows console code page cannot garble a name.
"""

import asyncio
import json
import sys

from pymobiledevice3 import exceptions
from pymobiledevice3.lockdown import create_using_usbmux
from pymobiledevice3.services.crash_reports import CrashReportsManager
from pymobiledevice3.services.diagnostics import DiagnosticsService
from pymobiledevice3.services.installation_proxy import InstallationProxyService
from pymobiledevice3.usbmux import list_devices

# Info.plist keys an app must declare before iOS lets it ask for the matching access. Declaring
# is not being granted: the grants themselves (TCC) are not readable over USB.
USAGE_KEYS = [
    "NSLocationAlwaysAndWhenInUseUsageDescription",
    "NSLocationAlwaysUsageDescription",
    "NSLocationWhenInUseUsageDescription",
    "NSMicrophoneUsageDescription",
    "NSCameraUsageDescription",
    "NSContactsUsageDescription",
    "NSPhotoLibraryUsageDescription",
    "NSCalendarsUsageDescription",
    "NSCalendarsFullAccessUsageDescription",
    "NSRemindersUsageDescription",
    "NSHealthShareUsageDescription",
    "NSMotionUsageDescription",
    "NSBluetoothAlwaysUsageDescription",
    "NSLocalNetworkUsageDescription",
    "NSUserTrackingUsageDescription",
    "NSFaceIDUsageDescription",
    "NSSpeechRecognitionUsageDescription",
    "NSAppleMusicUsageDescription",
    "NSHomeKitUsageDescription",
]

APP_ATTRIBUTES = [
    "CFBundleIdentifier",
    "CFBundleDisplayName",
    "CFBundleName",
    "CFBundleExecutable",
    "CFBundleShortVersionString",
    "ApplicationType",
    "UIBackgroundModes",
    "SignerIdentity",
    "IsAppClip",
    *USAGE_KEYS,
]


async def devices():
    found = []
    for device in await list_devices():
        entry = {"udid": device.serial, "connection": device.connection_type}
        try:
            # autopair=False: listing must never pop "Trust this computer?" on the phone.
            async with await create_using_usbmux(serial=device.serial, autopair=False) as lockdown:
                values = lockdown.all_values
                entry.update(
                    name=values.get("DeviceName"),
                    productType=values.get("ProductType"),
                    version=values.get("ProductVersion"),
                    paired=lockdown.paired,
                )
        except exceptions.PyMobileDevice3Exception:
            entry["paired"] = False
        found.append(entry)
    return found


async def overview(udid):
    async with await create_using_usbmux(serial=udid) as lockdown:
        values = lockdown.all_values
        disk = await lockdown.get_value("com.apple.disk_usage") or {}
        async with DiagnosticsService(lockdown) as diagnostics:
            battery = await diagnostics.get_battery() or {}
    data = battery.get("BatteryData") or {}
    return {
        "name": values.get("DeviceName"),
        "productType": values.get("ProductType"),
        "version": values.get("ProductVersion"),
        "build": values.get("BuildVersion"),
        "modelNumber": values.get("ModelNumber"),
        "regionInfo": values.get("RegionInfo"),
        "storage": {
            "total": disk.get("TotalDiskCapacity"),
            "dataCapacity": disk.get("TotalDataCapacity"),
            "dataAvailable": disk.get("TotalDataAvailable"),
        },
        "battery": {
            "percent": battery.get("CurrentCapacity"),
            "charging": battery.get("IsCharging"),
            "externalConnected": battery.get("ExternalConnected"),
            "cycleCount": battery.get("CycleCount"),
            "designCapacity": data.get("DesignCapacity"),
            "nominalCapacity": data.get("NominalChargeCapacity"),
            "rawMaxCapacity": data.get("AppleRawMaxCapacity"),
            # Hundredths of a degree Celsius.
            "temperature": battery.get("Temperature"),
            "voltage": battery.get("Voltage"),
            "adapterWatts": (battery.get("AdapterDetails") or {}).get("Watts"),
            "adapterName": (battery.get("AdapterDetails") or {}).get("Description"),
        },
    }


async def apps(udid):
    async with await create_using_usbmux(serial=udid) as lockdown:
        async with InstallationProxyService(lockdown) as proxy:
            listed = await proxy.browse({"ApplicationType": "User"}, APP_ATTRIBUTES)
            sizes = await proxy.browse(
                {"ApplicationType": "User"},
                ["CFBundleIdentifier", "StaticDiskUsage", "DynamicDiskUsage"],
            )
    size_of = {s.get("CFBundleIdentifier"): s for s in sizes}
    result = []
    for app in listed:
        bundle = app.get("CFBundleIdentifier")
        size = size_of.get(bundle, {})
        result.append({
            "id": bundle,
            "name": app.get("CFBundleDisplayName") or app.get("CFBundleName") or bundle,
            "version": app.get("CFBundleShortVersionString"),
            "executable": app.get("CFBundleExecutable"),
            "appSize": size.get("StaticDiskUsage"),
            "dataSize": size.get("DynamicDiskUsage"),
            "backgroundModes": app.get("UIBackgroundModes") or [],
            "usages": [key for key in USAGE_KEYS if key in app],
            "signer": app.get("SignerIdentity"),
            "isAppClip": bool(app.get("IsAppClip")),
        })
    return result


async def crashes(udid):
    async with await create_using_usbmux(serial=udid) as lockdown:
        async with CrashReportsManager(lockdown) as manager:
            # Names only: a report's contents can include what the app was doing.
            return [path.rsplit("/", 1)[-1] for path in await manager.ls("/", depth=2)]


ERRORS = [
    (exceptions.ConnectionFailedToUsbmuxdError, "no-driver"),
    (exceptions.NoDeviceConnectedError, "no-device"),
    (exceptions.DeviceNotFoundError, "no-device"),
    (exceptions.PasswordRequiredError, "locked"),
    (exceptions.PairingDialogResponsePendingError, "trust-pending"),
    (exceptions.UserDeniedPairingError, "trust-denied"),
    (exceptions.NotPairedError, "not-paired"),
    (exceptions.InvalidHostIDError, "not-paired"),
]


def main(argv):
    commands = {"devices": devices, "overview": overview, "apps": apps, "crashes": crashes}
    if len(argv) < 2 or argv[1] not in commands:
        print(json.dumps({"error": "usage", "message": __doc__}))
        return 2
    try:
        result = asyncio.run(commands[argv[1]](*argv[2:]))
        print(json.dumps(result))
        return 0
    except Exception as error:  # noqa: BLE001 - every failure must reach the app as JSON
        kind = next((name for cls, name in ERRORS if isinstance(error, cls)), "failed")
        print(json.dumps({"error": kind, "message": f"{type(error).__name__}: {error}"}))
        return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
