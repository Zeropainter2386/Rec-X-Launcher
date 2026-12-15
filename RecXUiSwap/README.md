# Rec-X title screen logo

RecXUiSwap is a BepInEx 6 IL2CPP plugin for the April 2023 Windows game. It replaces the logo on the connecting, connection error, Ready to Play, and switch-account loading pages before the canvas renders, as soon as the `TitleScreenUI` object exists. It does not search the rest of the game's UI unless image logging, a background target, or a name-only target is configured. The Ready to Play logo uses 90% of the original slot size and a vertical offset of 14% of the slot height.

## Installation

The Windows launcher bundles the DLL and logo from `release/`. After game installation and before Play, it copies any missing file into `BepInEx/plugins/RecXUiSwap/`, even when the online manifest is unavailable. This first-install step preserves existing files, including a customized logo. To distribute a replacement to existing installs, use the release manifest below.

## Publish an update to existing installations

1. Upload `release/RecXUiSwap.dll` and `release/logo.png` to the existing GitHub release tagged `files`, keeping both filenames.
2. Append the entries from `release/files.append.txt` to that release’s existing `files.txt` and upload the combined manifest. Keep the existing game file entries.
3. Open the launcher and click Play. It syncs both assets into `BepInEx/plugins/RecXUiSwap` before starting the game.

## Build locally

Point `RecXGameDir` to the game directory containing `BepInEx/core` and the generated `BepInEx/interop` assemblies.

```powershell
dotnet build RecXUiSwap/RecXUiSwap.csproj -c Release "-p:RecXGameDir=$env:LOCALAPPDATA\RecX\Game\RecRoom2023April"
```

The plugin DLL is written to `RecXUiSwap/bin/Release/netstandard2.1/`. The shipped logo is a square, transparent PNG. Fresh installs use the four April 2023 UI paths built into the plugin. Existing overrides are read from `BepInEx/config/org.recx.uiswap.cfg`. If an earlier test config has blank paths, close the game and remove those four target entries to regenerate their defaults.
