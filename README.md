# FlipModel

**Per-executable flip model switcher for fullscreen games on Windows.**

FlipModel sets the presentation path each game uses — Legacy Flip, Independent Flip, or a custom flag value — per executable, and can restore every change afterwards. It is the flip-switcher slice of [Vanta](https://github.com/neonekki/vanta), rebuilt as a focused standalone WinUI 3 app on .NET 10.

[![Release](https://img.shields.io/github/v/release/neonekki/flip-model-switcher?include_prereleases)](https://github.com/neonekki/flip-model-switcher/releases/latest)

---

## What it does

### Flip models

Writes the flip `Flags` value for a game executable under `HKCU\System\GameConfigStore\Children`.

| Mode | Value | Behavior |
|------|-------|----------|
| Legacy Flip | `0x211` | DWM composition is bypassed |
| Independent Flip | `0x11` | MPO on: Hardware Composed · MPO off: Hardware |
| Custom value | `1`–`FFFF` | Any hex value; undocumented bits, verify with PresentMon |

- Scan installed Steam and Epic games, or add any `.exe` by hand
- Search, multi-select, apply, and restore per executable
- Optional **Disable fullscreen optimizations** and **High DPI override** compatibility-layer flags
- Registry backup before the first write, plus per-game snapshots for restore
- Evidence notes and experimental warnings on risky modes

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

---

## Download

Get the latest `FlipModel.zip` from the [Releases page](https://github.com/neonekki/flip-model-switcher/releases). Extract `FlipModel.exe` and run it — it is a single self-contained executable (~67 MB); no .NET, Windows App SDK, or Visual C++ runtime install is needed on the target machine. The first launch unpacks its runtime into `%TEMP%\.net\FlipModel` (about 155 MB) and takes a second longer; later launches reuse it.

If the **.NET 10 Runtime (x64)** is already installed, `FlipModel-fdd.zip` is a smaller download (~31 MB). Its extracted exe is ~95 MB, and it will not start without that runtime.

---

## Build from source

Requires the .NET 10 SDK and the Windows 10 SDK (19041).

Single-file exe (what the release ships):

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=true -o dist\FlipModel
```

Output is `dist\FlipModel\FlipModel.exe` (one compressed file, ~67 MB) plus `LICENSE`. Copy the exe to any Windows 10/11 x64 machine and run it.

Framework-dependent .NET (smaller download, requires the .NET 10 Runtime on the target machine):

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained false -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=true -o dist\FlipModel-fdd
```

Folder build (faster startup, no temp extraction):

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o dist\FlipModel-folder
```

---

## Data & state

Everything lives in `%LOCALAPPDATA%\FlipModel`:

- `state.json` / `state.bak.json` — tracked games and history
- `backups\` — `.reg` exports taken before the first flip change
- `snapshots\` — saved FSE values for restore
- `logs\` — session and crash logs
- `icons\` — cached game icons

Settings (`Theme`, window size/position) live in `settings.json` in the same folder. State from Vanta is intentionally not imported.

---

## Caveats

- Flip flags are undocumented; use present-mode tools such as PresentMon to verify the result
- MPO changes `HKLM` and needs an administrator prompt and a Windows restart
- FSE and flip changes usually need the game to be relaunched
- No automated test suite; tested manually on Windows 10/11

---

## License

MIT. See [LICENSE](LICENSE).