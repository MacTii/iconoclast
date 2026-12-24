<div align="center">

<img src="src/Iconoclast.App/Assets/icon.png" alt="Iconoclast icon" width="96" />

# Iconoclast

**A free, open-source Android manager and debloater driven by ADB, with a read-only check-up for iPhones.**
Take back control of a device the manufacturer treats as its own.

[![CI](https://github.com/MacTii/iconoclast/actions/workflows/ci.yml/badge.svg)](https://github.com/MacTii/iconoclast/actions/workflows/ci.yml)
[![.NET](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/UI-Avalonia%2011-884DFF)](https://avaloniaui.net/)
[![Platform](https://img.shields.io/badge/platform-Windows-informational)](#requirements)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](#-contributing)

> **Every change is reversible.** Uninstalling, disabling, and restoring an app is written to a persistent log (SQLite) and can be undone — even after you restart the program. No package disappears for good without your decision.

![Iconoclast — Apps tab in demo mode](docs/screenshot-demo.png)

<sub>Apps tab · sizes, risk ratings, multi-select with quick-select profiles, fully reversible actions</sub>

![Iconoclast — privacy review](docs/screenshot-privacy.png)

<sub>Privacy tab · which apps can reach location, microphone, contacts, SMS…, when they last used it, with one-click revoke</sub>

![Iconoclast — security review](docs/screenshot-security.png)

<sub>Security tab · apps with the access stalkerware and banking trojans rely on, and weak phone settings</sub>

![Iconoclast — special access](docs/screenshot-special-access.png)

<sub>Security › Special access · who can draw over other apps, install apps, read usage or reach every file, as the phone grants it now</sub>

![Iconoclast — device dashboard](docs/screenshot-dashboard.png)

<sub>Dashboard · the phone at a glance, one-click backup to the PC and RAM / storage / battery meters</sub>

![Iconoclast — battery use per app](docs/screenshot-battery.png)

<sub>Dashboard · battery use since the last full charge, per app and per piece of hardware</sub>

![Iconoclast — iPhone dashboard](docs/screenshot-iphone.png)

<sub>Dashboard with an iPhone picked · battery health, storage, crashes and restarts, read over USB</sub>

<details>
<summary><b>More screenshots</b> (all in demo mode, every name and number fictional)</summary>

![Iconoclast — apps that start with the phone](docs/screenshot-startup.png)

<sub>Security › Starts with phone · apps woken as soon as the phone has started</sub>

![Iconoclast — contacts and texts review](docs/screenshot-messages.png)

<sub>Contacts & Texts › Review · scam texts and address-book clutter, found locally</sub>

![Iconoclast — contacts](docs/screenshot-contacts.png)

<sub>Contacts & Texts › Contacts · add, import from vCard and export the address book</sub>

![Iconoclast — data use per app](docs/screenshot-data.png)

<sub>Dashboard · mobile and Wi-Fi data per app over 30 days, with an undoable switch for background data</sub>

![Iconoclast — apps you don't use](docs/screenshot-unused.png)

<sub>Dashboard · apps not opened for a month or more</sub>

![Iconoclast — memory in use](docs/screenshot-memory.png)

<sub>Dashboard · what holds RAM right now, and which apps run in the background on their own</sub>

![Iconoclast — built-in file browser](docs/screenshot-files.png)

<sub>Files tab · browse, upload, pull and delete on the phone's storage</sub>

![Iconoclast — free up space](docs/screenshot-cleanup.png)

<sub>Files › Free up space · the largest folders, plus installers, large files and the thumbnail cache that could go</sub>

![Iconoclast — photos gallery](docs/screenshot-photos.png)

<sub>Photos tab · gallery with full-size preview, save to PC and undoable delete</sub>

![Iconoclast — live logcat](docs/screenshot-logcat.png)

<sub>Logcat tab · live device logs, color-coded by priority</sub>

![Iconoclast — change history](docs/screenshot-history.png)

<sub>History tab · every change with what it touched, undoable one by one</sub>

![Iconoclast — iPhone apps](docs/screenshot-iphone-apps.png)

<sub>Apps with an iPhone picked · every app with what it can ask for and do in the background</sub>

</details>

</div>

---

## Table of contents

- [Why Iconoclast](#why-iconoclast)
- [Features](#features)
- [Download](#download)
- [Requirements](#requirements)
- [Quick start](#quick-start)
- [Architecture](#architecture)
- [Roadmap](#roadmap)
- [Safety](#safety)
- [Privacy](#privacy)
- [Contributing](#-contributing)
- [Credits](#credits)
- [License](#license)

## Why Iconoclast

Existing tools are either closed and Windows-only (ADB AppControl — the better features sit behind a paywall) or focused purely on debloating (UAD-ng, Canta). Iconoclast combines both and bets on **honesty**: diagnosis, recommendation, risk rating, and **full undo** — instead of "magic cleaning" that apps simply rebuild anyway.

|                                | Iconoclast | ADB AppControl | UAD-ng |
| ------------------------------ | :--------: | :------------: | :----: |
| Free and open source           |     ✅      |    partial     |   ✅    |
| Debloat with risk rating       |     ✅      |       ✅        |   ✅    |
| Full change log + undo         |     ✅      |       ⚠️        |   ⚠️    |
| Battery/storage diagnostics    |     ✅      |       ✅        |   ❌    |
| Linux / macOS                  |  planned   |       ❌        |   ✅    |
| iPhone diagnostics (read-only) |     ✅      |       ❌        |   ❌    |

## Features

Organized into tabs: **Dashboard · Apps · Privacy · Security · Contacts & Texts · Files · Photos · Screen · Console · Logcat · History**. Android phones and iPhones share one device list: pick an iPhone and the Dashboard and Apps views switch to it, while the tabs that need Android's debugging tools step aside. Every view says what it is reading while it loads, so a slow phone never looks frozen.

- 📊 **Dashboard** — full device specification (manufacturer, chipset, security patch, resolution, DPI, ABI, kernel, bootloader, uptime…) with live RAM / storage / battery meters.
- 🗂️ **File browser** — navigate the phone's storage (`/sdcard`, `Download`, `DCIM`…), **pull files to the PC**, **upload** from the PC, and **delete** on the device.
- 🧹 **Free up space** — measures the top folders of the shared storage and lists what could go: downloaded installers (each one opened on the phone to say whether its app is installed, so you know if it is just a leftover), files over 25 MB and the gallery's thumbnail cache. App folders under `Android/` are left alone. Nothing is ticked by default; deleting takes a second click and cannot be undone.
- 🖼️ **Photos** — browse any folder (Camera, Screenshots, Download…) as a thumbnail gallery, newest first. Double-click a photo for a full-size view (arrow keys step through, Esc closes); open photos and videos in the PC's own viewer or player, save several at once, or delete them from the phone. A deleted file is copied to the PC first, and one undo in History puts it back where it was, with its original date, and the phone's gallery shows it again.
- 🖥️ **Screen** — capture a screenshot (with preview), record the screen, or **mirror the phone live** (scrcpy) in an interactive window.
- 💻 **ADB console** — run raw shell commands and read their output.
- 📜 **Logcat** — live device logs, color-coded by priority (error / warning / info / debug), with a substring filter.
- 🕓 **History** — the full change log with per-entry undo, naming the app or item each change touched. One phone keeps one history whether it is reached over USB or Wi-Fi, since entries are keyed by the phone's own serial number.
- 📱 **Device detection** via ADB + reading manufacturer, model, and Android version.
- 📶 **ADB over Wi-Fi** — switch a USB-connected phone to wireless debugging (`tcpip` + `connect`), then unplug and keep working untethered; or skip the cable altogether on Android 11+, pairing with the six-digit code from *Wireless debugging* (*Connect by IP…*, which also takes an address by hand). Phones reached over Wi-Fi are remembered: when the network blips or the phone sleeps, *Refresh* connects them again. The PC must be on the phone's network.
- 📦 **Package list** split into system / user with state (enabled, disabled, *sleeping* — put aside by the phone's own auto-disable until used — and uninstalled-restorable), **app size** and **data size** (sortable, to find the apps hogging storage), and each app's **real name and launcher icon** (adaptive and vector icons included), read straight from its APK on the device. Search matches names as well as package ids.
- 🔎 **App details** — highlight an app to see its version, target SDK, where it came from (Google Play, preinstalled, sideloaded…), install/update dates, its data and cache on the phone, whether it is running and how much RAM it uses, and every permission it requested, with the sensitive ones (location, camera, contacts, SMS…) flagged and their grant state.
- 🛡️ **Revoke / grant permissions** — take a runtime permission (microphone, location, contacts…) away from an app with one click, logged and undoable from History like any other change. **Force stop** a running app from the same panel.
- 🕵️ **Privacy review** — one screen for the whole phone: how many apps can reach your location, microphone, camera, contacts, SMS, calls, calendar and files, or hold special access (draw over other apps, install apps, read usage). Click a category to list those apps, pick one to see exactly what it holds and revoke it on the spot. It also shows when each app last *used* that access (from Android's app-op records), so an app that grabbed your location four minutes ago stands out from one that merely holds the permission.
- 🛡️ **Security review** — flags user-installed apps that hold the powers malware depends on (accessibility access, device administrator, reading all notifications, reading SMS or the call log without being the messaging app), apps hidden from the home screen that still hold sensitive permissions, and apps from outside Google Play; plus root, an outdated security patch, unencrypted storage and Play Protect scanning switched off. It is **not an antivirus** (there are no malware signatures) and it changes nothing: each finding links to the app, where it can be disabled, removed or have permissions revoked.
- 🔑 **Special access** — the powers Android grants outside the usual permission prompts (display over other apps, install unknown apps, usage access, modify system settings, all files access, accessibility, notification access, device admin), listed for the apps you installed as the phone grants them *now*, with who granted each one (you in Settings, or the phone's own software) and when it was last used. The app-op ones switch off with one click and come back exactly as they were from History; the rest open their Settings page on the phone, since Android lets only the owner change them.
- 🚀 **Starts with phone** — the apps you installed that Android wakes as soon as the phone has started. Where the phone allows it (older Android), one click switches off just their start-up receivers, undoable from History; newer Android lets only the app itself do that, so Iconoclast opens the app's page on the phone, where *Battery › Restricted* does the job. Alarm, calendar and reminder apps carry a warning, as their alarms may not come back after a restart.
- ✉️ **Contacts & Texts** — on a click, the *Review* view reads texts and contacts and flags likely scam texts: links from senders not in your contacts, shortened links, links to bare IP addresses and "pay / log in / act now" wording (English and Polish), plus texts sent to premium short numbers. In the address book it finds numbers saved more than once and premium-rate or satellite numbers. The *Contacts* and *Texts* views list the address book and the conversations (numbers matched to saved names, searchable by name, number or message text) and export them, contacts to vCard and texts to CSV. Nothing leaves your computer and no number is looked up online. Many phones refuse ADB access to texts (an LG on Android 8.1 does, too); contacts still work.
- 👥 **Add and move contacts** — add a contact from the computer, or copy contacts from a second connected phone or a vCard file (Android 2.1, 3.0 and 4.0 exports, Polish letters included). Only people the phone does not already have, matched by number in any format, are added. Contacts are saved on the phone itself, not in a Google account, and one undo in History removes exactly the ones that were added.
- 📲 **Install APKs** — drop an `.apk` on the window (or a folder saved by *Back up APK…*, base + splits together) or use *Install APK…*. Iconoclast reads the app's name and version from the file and asks before installing. A new app can be uninstalled again from History; replacing an installed app keeps its data but cannot be undone, since Android refuses downgrades.
- 💾 **APK backup** — copy the APKs of the highlighted or ticked apps (base + splits) to the PC before removing them, so they can be reinstalled even after a factory reset.
- 📤 **Export / import a selection** — save the ticked apps to a JSON file and tick the same set on another phone. Importing only ticks; nothing changes until you pick an action.
- 🏷️ **Brand filter** — show only the connected maker's own packages (e.g. `com.lge.*`) to spot manufacturer bloat fast.
- ☑️ **Multi-select + batch actions** — tick several apps (or pick a **Safe / Recommended / Aggressive** quick-select profile) and remove, disable, restore or enable them in one go.
- 🗑️ **Uninstall for the user** (`pm uninstall -k --user 0`) and **restore** (`cmd package install-existing`) — without a factory reset. An app you installed yourself has its APKs copied to the PC first, so the undo reinstalls it with its data kept and Google Play still listed as its source, so it keeps updating.
- 🔌 **Disable / enable** apps you do not want to remove.
- 🎚️ **Risk rating** per app on the UAD-ng scale (`Safe to remove` · `Advanced` · `Experts only` · `Do not remove`), backed by the **bundled UAD-ng database (~5,400 packages)** with offline lookups and short descriptions.
- 🧹 **Safe cache trim** (`pm trim-caches`) — does not delete app data.
- 🔋 **Battery report** (`dumpsys battery`) and **storage report** (`df /data`).
- 💾 **Back up to PC** — one click on the Dashboard copies photos and screenshots (`DCIM`, `Pictures`), contacts (vCard), texts (CSV, where the phone allows it) and the list of installed apps into a folder per phone. Running it again only fetches new photos; copied photos keep the date they were taken. Phone file names that Windows cannot store are cleaned, and nothing can be written outside the chosen folder.
- 🖼️ **Photos from a backup to another phone** — copies the photos of a *Back up to PC* folder onto the connected phone, into the same folders and with their dates kept. One cable is enough: back up the old phone, plug in the new one. Photos already there are skipped, a different photo with the same name gets a number instead of overwriting, and every copy is checked by size. Undo removes exactly the added photos, and only while the backup still has them.
- 📶 **Data use per app** — the last 30 days of mobile and Wi-Fi traffic per app on the Dashboard, flagging apps that spend mobile data in the background. One click restricts an app's background data (Android's own per-app switch: it stays off mobile data unless it is on screen); the change is logged and can be undone from History.
- 💤 **Apps you don't use** — the apps in the app drawer that were not opened for a month or more, longest first, from Android's own app-standby records (`dumpsys usagestats`), so it works on phones that keep only days of usage history. System apps are listed only when the catalog rates them safe to remove, and an app is never called unused for longer than it has been installed. One click disables an app, logged and undoable from History.
- 🧠 **Memory in use** — on request, what each app holds in RAM right now (`dumpsys meminfo`, its processes added up) and why Android keeps it: on screen, a background service, or merely cached. Cached apps are labelled as such, since Android frees that memory by itself; a *Stop* button appears only for user-installed apps that run in the background on their own.
- 🪫 **Battery use per app** — what drained the battery since the last full charge (`dumpsys batterystats`): apps, hardware (screen, mobile network, Wi-Fi, GPS…) and Android's own services (audio server, Bluetooth, the adb connection itself) by mAh and share, in both the old and the Android 12+ report format, flagging apps that keep the phone awake in the background or lean on GPS or mobile data, and apps the user exempted from battery optimization. Android only counts while the phone is unplugged, so a phone kept on the cable shows little; connect over Wi-Fi to look at a day's use.
- ↩️ **Logging and undo** for every change, persisted in SQLite.
- 🎨 **Buttons say what they do** — blue marks a view's main step, red anything that takes something away on the phone; everything else stays grey.
- 💡 **Remembers your setup** — window size and position, the app-list filters and whether the details panel is shown carry over to the next run.
- 🍏 **iPhone** — connect an iPhone over USB and pick it in the device list to read, without changing anything: model and iOS version, storage, **battery health** (the capacity it holds against when new, charge cycles against what Apple rates the battery for, temperature), every app you installed with its size and data, what it can ask for (location, also in background, contacts, photos, tracking…) and what it may do in the background, with apps signed outside the App Store put first. *Crashes and restarts* sums up the last 30 days from the names of the phone's diagnostic reports, never their contents: restarts on its own, memory running short, app crashes and processes iOS caught draining the battery. iOS does not let a computer see which permissions were granted, nor remove its own apps, so Iconoclast only looks. It runs on [pymobiledevice3](https://github.com/doronz88/pymobiledevice3), which Iconoclast sets up on first use in its own folder.
- 🧪 **Demo mode** (`--demo`) — explore the interface without a phone connected.

## Download

Each [release](https://github.com/MacTii/iconoclast/releases) has a ready-to-run Windows build: unzip it and start `Iconoclast.exe`, no .NET install needed. If there is no `adb` on the PC, the app offers to download it: one click fetches Google's [platform tools](https://developer.android.com/tools/releases/platform-tools) (about 8 MB, under Google's terms, which is why adb is not shipped in the zip) and keeps `adb` in your user folder.

## Requirements

- **.NET 11 SDK** — only to build from source; the release build needs nothing installed.
- **adb** — the program looks for it in this order, and offers to download it from Google when none is found:
  1. `tools/adb/adb.exe` next to the app,
  2. the `ICONOCLAST_ADB` environment variable,
  3. the copy downloaded through the app (`%LOCALAPPDATA%\Iconoclast\platform-tools`),
  4. `adb` on your `PATH`.
- **scrcpy** *(optional)* — only needed for the live screen mirror. If it is missing, the Screen tab offers **Download scrcpy**: Iconoclast fetches the pinned Windows build from the project's GitHub releases, checks it against the published SHA-256 and keeps it in `%LOCALAPPDATA%\Iconoclast\scrcpy`. When a newer Iconoclast pins a newer scrcpy, the Screen tab offers to update the copy it downloaded. A copy in `tools/scrcpy/`, the `ICONOCLAST_SCRCPY` variable or your `PATH` is used as well, and left for you to update.
- On the phone: **Developer options → USB debugging** and an authorized computer.
  Xiaomi also requires: *USB debugging (Security settings)*.
- **For iPhones** *(optional)*: nothing to install by hand. While no phone is connected, the Dashboard offers to set up iPhone support: Iconoclast downloads a Python of its own and pymobiledevice3 into `%LOCALAPPDATA%\Iconoclast\ios` (about 300 MB), and, unless Apple Devices or iTunes already provides it, Apple's iPhone USB driver. Apple publishes that driver only inside the iTunes installer, so Iconoclast downloads it from apple.com, checks Apple's signature, takes out *Apple Mobile Device Support* alone and installs it after one Windows permission prompt; iTunes itself is not installed. When a newer Iconoclast is built for a newer pymobiledevice3, the iPhone Dashboard offers *Update iPhone support*, which updates it in place in a few seconds. Unlock the iPhone and tap *Trust* on first connection.

## Quick start

```bash
git clone https://github.com/MacTii/iconoclast.git
cd iconoclast
dotnet build

# demo mode — no phone, sample data
dotnet run --project src/Iconoclast.App -- --demo

# normal — connect a phone and run
dotnet run --project src/Iconoclast.App
```

## Architecture

Clean Architecture — dependencies point inward, and the ADB library is hidden behind its own interface.

```
src/
  Iconoclast.Domain          entities and enums — zero dependencies
  Iconoclast.Application      contracts (IDeviceService, IChangeLog, IPackageCatalog)
                             + DeviceManager  (action → log → undo)
  Iconoclast.Infrastructure   AdvancedSharpAdbClient behind IAdb, AndroidDeviceService,
                             SQLite (change log), risk catalog, DemoDeviceService,
                             APK reader (manifest + resources.arsc, SkiaSharp icon renderer)
  Iconoclast.App              UI: Avalonia + MVVM (CommunityToolkit.Mvvm)
tests/
  Iconoclast.Infrastructure.Tests   parsers for adb and iPhone output, the change log and undo,
                                    scam-text and contact checks, safe downloads
```

Invariants:

- **The UI never calls `IDeviceService` directly** — everything goes through `DeviceManager`, so every change is logged and reversible.
- **The ADB library is hidden behind `IAdb`** — we test the `pm`/`dumpsys` parsers without a device.
- **iPhones have their own read-only contract, `IIosDeviceService`** — a small Python bridge (`Ios/ios_bridge.py`, shipped inside the app) asks pymobiledevice3 for named fields only, since an app's full `Info.plist` carries its developers' API keys.

## Roadmap

- [x] MVP: device detection, app list, uninstall/disable/restore, change log + undo
- [x] Battery and storage diagnostics
- [x] Demo mode
- [x] Tabbed shell: Dashboard, Apps, Files browser, ADB console, History (with undo)
- [x] RAM reporting + device-spec dashboard
- [x] File operations: pull to PC, upload (push), delete on the device
- [x] Photos gallery (DCIM) with thumbnails + save to PC
- [x] Screen: screenshot (with preview) + screen recording, save to PC
- [x] Live screen mirror (scrcpy)
- [x] App sizes (MB), multi-select + batch actions, *Safe / Recommended / Aggressive* quick-select profiles
- [x] Import the UAD-ng package database (~5,400 packages) for offline risk/descriptions
- [x] Real APK icons (on-device extraction)
- [x] Per-manufacturer filtering (brand-only app view)
- [x] Live Logcat (color-coded, filterable)
- [x] Connect over Wi-Fi (ADB TCP/IP)
- [x] App details panel with permissions, APK backup, selection export/import
- [x] Per-app data/cache/RAM, permission revoke/grant (undoable), force stop
- [x] Phone-wide privacy review by permission category
- [x] Install APKs (drag and drop, split APKs included)
- [x] Single-file Windows build published with each release
- [x] Security review (stalkerware traits, root, patch level, Play Protect)
- [x] Scam-text and contacts review, contacts and texts export
- [x] Add contacts, or copy the missing ones from another phone or a vCard file (undoable)
- [x] Storage cleanup (leftover installers, large files, thumbnail cache)
- [x] Battery use per app since the last full charge
- [x] One-click, incremental backup of photos, contacts, texts and the app list
- [x] Copy a backup's photos to another phone (undoable)
- [x] Data use per app, with a reversible background-data restriction
- [x] Privacy review shows when each app last used location, microphone, camera, contacts and the rest
- [x] Apps you don't use, memory in use per app, photo preview with undoable delete
- [x] Special access overview and apps that start with the phone (undoable where Android allows it)
- [x] One change history per phone over USB and Wi-Fi
- [x] Wi-Fi without the first USB connection (Android 11+ pairing code) and automatic reconnect
- [x] iPhone diagnostics via `pymobiledevice3`: battery health, storage, apps, crashes and restarts
- [x] iPhone support set up in one click, without iTunes or Apple Devices
- [x] scrcpy downloaded on demand, with updates offered for the tools Iconoclast installed
- [ ] Linux and macOS builds
- [ ] iPhones over Wi-Fi

## Safety

Debloating can break phone features if you remove the wrong package (e.g. SMS, bootloop). That is why:

- every change is **reversible** and recorded in the log,
- packages carry a **risk rating**, and critical system ones are marked `Do not remove`,
- uninstalling affects **user 0 only** (`-k`), so it can be undone without a reset.

iPhones are only read, never changed.

Use at your own risk. Back up before larger changes.

## Privacy

Iconoclast has no account, telemetry or analytics. Everything it reads from a phone stays on your PC, and the scam-text and contact checks run locally. It goes online only when you click a download: adb from Google, scrcpy from its GitHub releases, and for iPhones a Python package from NuGet, pymobiledevice3 from PyPI and Apple's driver from apple.com. Each is pinned to a version and checked against a hash or Apple's signature where the publisher provides one.

## 🤝 Contributing

Pull requests are welcome. Entries for the risk catalog for specific manufacturers (Samsung One UI, Xiaomi HyperOS, …) are especially useful.

## Credits

The bundled package risk database (`src/Iconoclast.Infrastructure/Catalog/uad_lists.json`) is derived from the
[Universal Android Debloater Next Generation](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation)
(UAD-ng) project — slimmed to package → removal/description. Huge thanks to the UAD-ng community for maintaining it.

Iconoclast also stands on:

- [AdvancedSharpAdbClient](https://github.com/SharpAdb/AdvancedSharpAdbClient) and [Avalonia](https://avaloniaui.net/), bundled,
- [scrcpy](https://github.com/Genymobile/scrcpy) (Apache-2.0) and [pymobiledevice3](https://github.com/doronz88/pymobiledevice3) (GPL-3.0), downloaded on request and run as separate programs, not bundled.

## License

Iconoclast's own code is [MIT](LICENSE). The bundled UAD-ng package list is distributed under **GPL-3.0** by its
authors; it is included here for the same debloating purpose. If you redistribute a build, keep this attribution and
review GPL-3.0 compatibility for your use.

---

<sub>Android is a trademark of Google LLC; iPhone and iOS are trademarks of Apple Inc. Iconoclast is not affiliated with or endorsed by Google, Apple, or any phone manufacturer.</sub>
