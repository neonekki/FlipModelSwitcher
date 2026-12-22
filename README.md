<div align="center">

<img src="docs/icon.png" width="96" height="96" alt="FlipModel icon">

# FlipModel

**Choose how each fullscreen game presents its frames on Windows, per executable, and undo it any time.**

[![Latest release](https://img.shields.io/github/v/release/neonekki/FlipModelSwitcher?style=flat-square&labelColor=444444&color=000000&label=release)](https://github.com/neonekki/FlipModelSwitcher/releases/latest)
[![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-000000?style=flat-square&labelColor=444444&color=000000)](#needs)
[![License: GPLv3](https://img.shields.io/badge/license-GPLv3-000000?style=flat-square&labelColor=444444&color=000000)](LICENSE)

[Download](#download) · [Features](#features) · [Build](#build-from-source) · [Report a problem](https://github.com/neonekki/FlipModelSwitcher/issues)

<img src="docs/screenshot.png" width="900" alt="FlipModel games page in the OLED theme">

</div>

## Download

1. Get **`FlipModel.exe`** from the [latest release](https://github.com/neonekki/FlipModelSwitcher/releases/latest).
2. Run it. It is one file of about 15 MB. There is nothing to extract or install.

The first launch unpacks the app into `%TEMP%\.net\FlipModel` (about 15 MB). Later launches reuse it.

## Needs

| What | Why | Link |
|---|---|---|
| Windows 10 (1809 or newer) or Windows 11, x64 | The app is 64-bit | |
| .NET 10 Desktop Runtime x64 | Runs the app | [Download from Microsoft](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) |
| Windows App Runtime 2.7 x64, or a newer 2.x | Draws the window (WinUI 3) | [Download from Microsoft](https://aka.ms/windowsappsdk/2.7/latest/windowsappruntimeinstall-x64.exe) |

If something is missing, Windows shows a popup that says what it is, with the download link.

## Features

- **Flip mode per game**: Legacy Flip, Independent Flip or a custom flag value, written per executable.
- **Finds your games**: scans Steam, Epic, GOG and Ubisoft Connect, plus every executable Windows registered in GameConfigStore. Add any other `.exe` by hand. Added executables are remembered.
- **One entry per game**: picks the executable that owns the game window (the one Windows registered, an Unreal `-Shipping.exe`, or the best name and size match). Bundled tools, launchers and crash reporters are hidden.
- **Clear status**: shows each game's current mode, a **Running** badge, DirectX badges, and a warning icon when Windows has not registered the game yet.
- **Search and select**: search, show only changed games, select several, then apply or restore.
- **Compatibility flags**: optional **Disable fullscreen optimizations** and **High DPI override**, per user or for all users.
- **System page**: switch multiplane overlay (MPO) on or off, and set the fullscreen exclusive (FSE) flags.
- **Undo**: a registry backup before the first write, and a snapshot per game for restore.
- **Right-click a game** to open its folder, copy its path or see its change history.
- **PresentMon guide** above the mode list explains each present mode. Risky modes carry evidence notes and experimental warnings.
- **Themes**: System, Light, Dark and OLED. System follows Windows and picks OLED when the taskbar is black. OLED has a faint animated background that pauses when FlipModel loses focus. You can turn it off in Settings.

## How to use

1. Pick a **flip mode**. Independent Flip is the safe default.
2. Tick the games in the list, or add any `.exe` with **Add .exe**.
3. Press **Apply**, then restart the game.
4. Check the result with [PresentMon](https://github.com/GameTechDev/PresentMon).

| Mode | Value | Behavior |
|---|---|---|
| **Legacy Flip** | `0x211` | DWM composition is bypassed |
| **Independent Flip** | `0x11` | MPO on: Hardware Composed. MPO off: Hardware |
| **Custom value** | `1` to `FFFF` | Any hex value. The bits are undocumented, so verify with PresentMon |

<details>
<summary>What Apply writes to the registry</summary>

<br>

FlipModel writes the flip `Flags` value for the game executable under `HKCU\System\GameConfigStore\Children`. Windows sometimes keeps duplicate entries for one executable. FlipModel writes all of them.

Windows creates a GameConfigStore entry only for some games. Without one there is nowhere for the flip flag to live. FlipModel marks those games with a warning icon, and Apply creates the entry the way Windows does:

| Value | Written as |
|---|---|
| Key name | lowercase GUID without braces |
| `MatchedExeFullPath`, `Flags` | the executable and the chosen mode |
| `Type` | `1` |
| `Revision` | copied from an entry Windows wrote |
| `Parent` | the lowercase file name, DPAPI-encrypted for the current user |
| `GameDVR_GameGUID` | a new GUID |
| `LastAccessed` | the current time (FILETIME) |
| `Parents\<SHA-1 of the lowercase file name>` | `Children` lists the new entry |

Entries that miss some of these values, for example ones made by FlipModel 1.5 or older, are completed on the next Apply. Restore deletes an entry FlipModel created, along with its `Parents` link.

</details>

<details>
<summary>Compatibility flags: fullscreen optimizations and High DPI</summary>

<br>

Choosing a mode sets **Disable fullscreen optimizations** to match it: on for Legacy Flip, off for Independent Flip, which needs fullscreen optimizations. You can change it and **High DPI override (Application)** before you press Apply. FlipModel also removes the DPI modes that would fight the override (`DPIUNAWARE`, `GDIDPISCALING`).

| Scope | Where it is written | Needs admin |
|---|---|---|
| Default | `HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers` | No |
| **Apply compatibility flags for all users** | `HKLM\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers` | Yes, one UAC prompt |

- All-user flags apply to every Windows account on the PC and survive sign-outs. Some launchers need that, such as FiveM and similar subprocess-based games. Restoring a game removes the all-user entry again, with another UAC prompt.
- The flip `Flags` value itself always stays under `HKCU`.
- Untick a box and press **Apply** to remove that flag again. The compatibility-layer token is deleted, not left in place.
- The High DPI override sets the `HIGHDPIAWARE` layer token. That is the value the Properties > Compatibility > *Change high DPI settings* dialog stores for **Application** scaling. Restart the game for it to apply. A game that already declares per-monitor DPI awareness is unaffected, because it never used Windows scaling.
- Apply the flags to the executable that owns the window, not only to the launcher. FiveM, for example, runs `FiveM_bXXXX_GTAProcess.exe` from `%LOCALAPPDATA%\FiveM\FiveM.app\data\cache\subprocess`. That file name changes with FiveM updates, so add the current one with **Add .exe**.

</details>

<details>
<summary>System page: MPO and FSE values</summary>

<br>

**Multiplane overlay (MPO)** turned off writes `OverlayTestMode = 5` to `HKLM\SOFTWARE\Microsoft\Windows\Dwm`. Turned on, it removes that value. It needs an administrator prompt and a Windows restart.

**Set optimal FSE flags** writes five GameDVR values to `HKCU\System\GameConfigStore`. They prefer true exclusive fullscreen over borderless flip. **Restore flags** puts the previous values back.

- `GameDVR_DSEBehavior = 2`
- `GameDVR_DXGIHonorFSEWindowsCompatible = 0`
- `GameDVR_FSEBehavior = 2`
- `GameDVR_FSEBehaviorMode = 1`
- `GameDVR_HonorUserFSEBehaviorMode = 1`

</details>

## Good to know

> [!WARNING]
> **The flip mode does not work in DirectX 12.** DirectX 12 always presents through the flip model and ignores this flag.

- **DX11 / DX12 badge**: the game contains both. The mode works when the game runs in DirectX 11, so choose that in its graphics settings or launch options.
- **DX12 badge**: no DirectX 11 was found, so the mode will most likely not take effect.
- FlipModel reminds you before it applies to either. The badges come from the game's files. They cannot tell whether the game really offers a DirectX 11 setting.
- **Flip flags are undocumented.** Check the result with PresentMon. Restore the previous value if a game stutters, flickers or shows a black screen.
- Flip and FSE changes usually need the game to be relaunched.
- **To undo**: **Restore selected** puts back the values each game had before. **Delete all values** removes the flip entry and both compatibility layers for the selected games, even when FlipModel has no saved values. Windows and the game then recreate the defaults on the next launch.
- **To remove**: restore your games and the FSE flags first, and turn MPO back on if you turned it off. Then delete `FlipModel.exe`, `%LOCALAPPDATA%\FlipModel` and `%TEMP%\.net\FlipModel`.

<details>
<summary>How DirectX 11 and 12 are detected</summary>

<br>

- DirectX 12: the exe imports `d3d12.dll`, the folder ships the DirectX 12 Agility SDK, or the running game has `d3d12.dll` loaded.
- DirectX 11: the exe, or the engine DLL it loads, names `D3D11CreateDevice`.

</details>

<details>
<summary>Files and administrator rights</summary>

<br>

Everything lives in `%LOCALAPPDATA%\FlipModel`:

| Path | Contents |
|---|---|
| `settings.json` | Theme, background animation, added executables, window size |
| `state.json`, `state.bak.json` | Tracked games and history. A corrupt `state.json` falls back to the backup |
| `backups\` | `.reg` exports taken before the first flip change. The last three runs are kept |
| `snapshots\` | Saved FSE values for restore |
| `logs\` | Session and crash logs. `session.log` rotates at 1 MB, plus one `session.old.log` |
| `icons\` | Cached game icons. Icons of games no longer listed are deleted after each scan |
| `dx12-cache-v3.json` | DirectX 11 and 12 detection results, keyed by file size and date |

Leftover admin-task files in `%TEMP%\FlipModel` are removed at startup. State from Vanta is not imported.

The app runs without administrator rights. Admin actions go through `FlipModel.exe --elevated-task <request>` with a standard UAC prompt. The elevated process writes to the signed-in user's registry hive and data folder, so it also works when a standard account elevates with an administrator's password. Every flip action and task shows on the Activity page and in `logs\session.log`. **History** on that page lists every change FlipModel has made.

</details>

## Keyboard and command line

| Key | Action |
|---|---|
| `Ctrl+F` | Search games |
| `F5` | Scan for games again |

There are no commands for daily use. `--elevated-task` is used by the app itself.

## Build from source

Needs the .NET 10 SDK and the Windows 10 SDK (19041).

```powershell
dotnet publish src\FlipModel\FlipModel.csproj -c Release -o dist
```

Output: `dist\FlipModel.exe`. It uses the .NET and Windows App runtimes installed on the PC (see [Needs](#needs)). There is no automated test suite. The app is tested by hand on Windows 10 and 11.

## Credits and license

FlipModel is the flip switcher of Vanta, another neonekki app, rebuilt as a small standalone WinUI 3 app.

GNU General Public License v3. See [LICENSE](LICENSE).

---

More by neonekki: [SwiftRes](https://github.com/neonekki/SwiftRes) · [OpenNVRAM Editor](https://github.com/neonekki/OpenNvramEditor) · [ResolutionHub](https://github.com/neonekki/ResolutionHub)
