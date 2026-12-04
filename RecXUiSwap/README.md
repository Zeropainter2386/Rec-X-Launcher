# Rec-X title screen logo

RecXUiSwap is a BepInEx 6 IL2CPP plugin for the April 2023 Windows game. It replaces the logo on the connecting, connection error, Ready to Play, and switch-account loading pages before the canvas renders. The Ready to Play logo uses 90% of the original slot size and a vertical offset of 14% of the slot height.

## Publish the game files

1. Upload `release/RecXUiSwap.dll` and `release/logo.png` to the existing GitHub release tagged `files`, keeping both filenames.
2. Append the entries from `release/files.append.txt` to that release’s existing `files.txt` and upload the combined manifest. Keep the existing game file entries.
3. Open the launcher and click Play. It syncs both assets into `BepInEx/plugins/RecXUiSwap` before starting the game.

## Build locally

Point `RecXGameDir` to the game directory containing `BepInEx/core` and the generated `BepInEx/interop` assemblies.

```powershell
dotnet build RecXUiSwap/RecXUiSwap.csproj -c Release "-p:RecXGameDir=$env:LOCALAPPDATA\RecX\Game\RecRoom2023April"
```

The plugin DLL is written to `RecXUiSwap/bin/Release/netstandard2.1/`. The shipped logo is a square, transparent PNG. Fresh installs use the four April 2023 UI paths built into the plugin. Existing overrides are read from `BepInEx/config/org.recx.uiswap.cfg`. If an earlier test config has blank paths, close the game and remove those four target entries to regenerate their defaults.
