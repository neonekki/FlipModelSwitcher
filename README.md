# FlipModelSwitcher

<div align="center">

<img src="docs/icon.png" width="88" alt="FlipModel icon" />

**Per-executable flip model switcher for fullscreen games on Windows.**

[![Latest release](https://img.shields.io/github/v/release/neonekki/FlipModelSwitcher?style=flat-square)](https://github.com/neonekki/FlipModelSwitcher/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/neonekki/FlipModelSwitcher/total?style=flat-square)](https://github.com/neonekki/FlipModelSwitcher/releases)
[![License](https://img.shields.io/github/license/neonekki/FlipModelSwitcher?style=flat-square)](LICENSE)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?style=flat-square&logo=windows11&logoColor=white)](#download)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet&logoColor=white)](#build-from-source)

FlipModel sets the presentation path each game uses — Legacy Flip, Independent Flip, or a custom flag value — per executable, and can restore every change afterwards. It is the flip-switcher slice of [Vanta](https://github.com/neonekki/vanta), rebuilt as a focused standalone WinUI 3 app.

<a href="docs/screenshots/main.png"><img src="docs/screenshots/main.png" width="900" alt="FlipModel main window with three games selected" /></a>

</div>

## Download

Grab **`FlipModel.zip`** from the [latest release](https://github.com/neonekki/FlipModelSwitcher/releases/latest), extract it, and run `FlipModel.exe`.

It is a single self-contained executable (~67 MB). No .NET, Windows App SDK, or Visual C++ runtime install is required. The first launch unpacks its runtime into `%TEMP%\.net\FlipModel` (about 155 MB) and takes a second longer; later launches reuse it.

> Windows 10 or 11, x64.

## Quick start

1. Pick a **flip mode** — Independent Flip is the safe default.
2. Tick the games in the list, or add any `.exe` with **Add .exe**.
3. Press **Apply**. The change is written per executable and can be reverted with **Restore selected**, or wiped completely with **Delete all values** so Windows and the game rebuild their defaults on the next launch.

## What it does

### Flip models

Writes the flip `Flags` value for a game executable under `HKCU\System\GameConfigStore\Children`.

| Mode | Value | Behavior |
|------|-------|----------|
| **Legacy Flip** | `0x211` | DWM composition is bypassed |
| **Independent Flip** | `0x11` | MPO on: Hardware Composed · MPO off: Hardware |
| **Custom value** | `1`–`FFFF` | Any hex value; undocumented bits, verify with PresentMon |

- Scan installed **Steam** and **Epic** games, or add any `.exe` by hand
- Search, multi-select, apply, and restore per executable
- Optional **Disable fullscreen optimizations** and **High DPI override** compatibility-layer flags, per user or for all users
- Registry backup before the first write, plus per-game snapshots for restore
- Evidence notes and experimental warnings on risky modes

### Compatibility flags

Tick **Disable fullscreen optimizations** and/or **High DPI override (Application)** before pressing Apply. FlipModel writes them next to the flip flag and removes the DPI modes that would fight the override (`DPIUNAWARE`, `GDIDPISCALING`).

| Scope | Where it is written | Needs admin |
|------|---------------------|-------------|
| Default | `HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers` | No |
| **Apply compatibility flags for all users** | `HKLM\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers` | Yes, one UAC prompt |

All-user flags apply to every Windows account on the PC and survive sign-outs, which some launchers (FiveM and similar subprocess-based games) need. Restoring a game removes the all-user entry again (another UAC prompt). The flip `Flags` value itself always stays under `HKCU`.

Untick a box and press **Apply** to remove that flag again; the compatibility-layer token is deleted rather than left in place. **Delete all values** goes further and removes the flip entry and both compatibility layers for the selected games, even when FlipModel has no saved values, so Windows and the game recreate the defaults on the next launch.

The High DPI override sets the `HIGHDPIAWARE` layer token, the same value the Properties → Compatibility → *Change high DPI settings* dialog stores for **Application** scaling. The game must be restarted for it to apply. A game that already declares per-monitor DPI awareness is unaffected, because it never used Windows scaling in the first place.

Apply the flags to the executable that actually owns the window, not just the launcher. FiveM, for example, runs `FiveM_bXXXX_GTAProcess.exe` from `%LOCALAPPDATA%\FiveM\FiveM.app\data\cache\subprocess`; that file name changes with FiveM updates, so add the current one with **Add .exe**.

### System row

- **Multiplane overlay (MPO)** toggle — writes or removes `HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayTestMode` (administrator; restart Windows for it to take effect)
- **Set optimal FSE flags** — writes five GameDVR values that prefer true exclusive fullscreen over borderless flip:
  - `GameDVR_DSEBehavior = 2`
  - `GameDVR_DXGIHonorFSEWindowsCompatible = 0`
  - `GameDVR_FSEBehavior = 2`
  - `GameDVR_FSEBehaviorMode = 1`
  - `GameDVR_HonorUserFSEBehaviorMode = 1`
  - Snapshot/restore included

### Elevation and activity

The UI runs unelevated. Admin actions go through `FlipModel.exe --elevated-task <request>` with a standard UAC prompt. Every task streams into the Activity pane and `%LOCALAPPDATA%\FlipModel\logs`.

## Screenshots

<div align="center">

| OLED black | Gray white |
|:---:|:---:|
| <a href="docs/screenshots/main.png"><img src="docs/screenshots/main.png" width="440" alt="FlipModel in OLED black" /></a> | <a href="docs/screenshots/light.png"><img src="docs/screenshots/light.png" width="440" alt="FlipModel in gray white" /></a> |

| Settings | Activity |
|:---:|:---:|
| <a href="docs/screenshots/settings.png"><img src="docs/screenshots/settings.png" width="440" alt="FlipModel settings dialog" /></a> | <a href="docs/screenshots/activity.png"><img src="docs/screenshots/activity.png" width="440" alt="FlipModel activity pane" /></a> |

</div>

## Build from source

Requires the .NET 10 SDK and the Windows 10 SDK (19041).

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -r win-x64 -p:Platform=x64 `
  --self-contained true -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=true `
  -o dist\FlipModel
```

Output is `dist\FlipModel\FlipModel.exe` (one compressed file, ~67 MB) plus `LICENSE`. Copy the exe to any Windows 10/11 x64 machine and run it.

Folder build (faster startup, no temp extraction):

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -r win-x64 -p:Platform=x64 `
  --self-contained true -p:WindowsAppSDKSelfContained=true -o dist\FlipModel-folder
```

## Data & state

Everything lives in `%LOCALAPPDATA%\FlipModel`:

- `state.json` / `state.bak.json` — tracked games and history
- `backups\` — `.reg` exports taken before the first flip change
- `snapshots\` — saved FSE values for restore
- `logs\` — session and crash logs
- `icons\` — cached game icons

Settings (`Theme`, window size/position) live in `settings.json` in the same folder. State from Vanta is intentionally not imported.

## Caveats

- Flip flags are undocumented; use present-mode tools such as PresentMon to verify the result
- MPO changes `HKLM` and needs an administrator prompt and a Windows restart
- FSE and flip changes usually need the game to be relaunched
- No automated test suite; tested manually on Windows 10/11

## License

GPLv3. See [LICENSE](LICENSE).
