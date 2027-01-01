# Doujin Shop Simulator modding research

This research covers the installed Steam release of Doujin Shop Simulator by Yonekodo Works. The Russian Steam title translates as "Doujinshi Shop Simulator." The build details come from the binaries, .NET metadata, `StreamingAssets` files and `Player.log`.

## Examined build

| Parameter | Verified value |
| --- | --- |
| Title and developer (`app.info`) | `Doujin Shop Simulator`, `Yonekodo Works` |
| Steam AppID / Depot / BuildID | `5538640` / `5538641` / `27641592` (manifest `3708809377772658173`) |
| Release and internal versions | `0.2.28.3` / `0.1.9216`, edition `Steam (uncensored)` |
| Commit and build time | `06d3db852fad6a59c27531635517c65f193a1e73`, `2026-12-24 03:21 UTC` |
| Size on disk | `3 585 655 617` bytes (~3.34 GiB) |
| Engine | Unity `6000.3.30f1` (`2fdaaa454674`, Unity 6.3 branch) |
| Platform and architecture | Windows x86-64 (PE32+ GUI), run on Linux under `Proton - Experimental` (`11.0-100`) |
| Scripting backend | Mono (`MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll`), with no IL2CPP |
| .NET target profile | `netstandard 2.1.0.0`, CLR metadata `v4.0.30319`, `mscorlib 4.0.0.0` |
| Obfuscation and DRM | The assemblies are unobfuscated. `HsSteam.RequireSteamLaunch = false` disables the forced Steam relaunch in the release build. |
| Graphics and UI | Direct3D 12 (through `vkd3d-proton` on Linux), URP, and UI Toolkit (`UIElements`) with MVVM |
| Steam Workshop | None |

## Paths relative to the Steam library

- Game installation at `steamapps/common/Doujin Shop Simulator`
- Data and assemblies at `steamapps/common/Doujin Shop Simulator/DoujinShopSimulator_Data`
- Proton prefix at `steamapps/compatdata/5538640/pfx`
- Saves and `Player.log` at `steamapps/compatdata/5538640/pfx/drive_c/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator`
- Steam AutoCloud cache at `userdata/<account-id>/5538640/remotecache.vdf`, relative to the Steam client directory

## Code and content modding

The game runs on unobfuscated Mono x64. All 26 `Hshop.*.dll` assemblies decompile to readable C# with the original class, field and namespace names. The game has no monolithic `Assembly-CSharp.dll`. `Hshop.UI.ViewModels.dll` separates the UI from game logic.

`UnityPlayer.dll` imports `WINHTTP.dll` directly, so the standard BepInEx 5 loader (Doorstop 4) can attach under Proton with the Steam launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%`. At startup, `HsJitWarmup` prepares game methods on a background thread, which affects when Harmony patches should attach.

Saves use plain JSON. About 1.2 GB of illustrations, CG scenes, portraits and catalogue assets sit in `StreamingAssets/_Local/` as loose files.

At the time of inspection, `BepInEx_win_x64_5.4.23.6.zip` was cached in `/opt/modding-cache/` pending extraction into the game directory. The host already had the .NET 8 SDK, `ilspycmd`, AssetRipper, UABEAvalonia, mono-utils, 7z and protontricks.

## Research notes

- Engine, graphics, Mono/.NET, UI Toolkit, UniVRM, native plugins, the 26 `Hshop.*.dll` assemblies and startup order. [Stack and assembly architecture](game/stack-and-architecture.md)
- Proton, BepInEx 5.4.23.x and BepInEx 6 Mono, `winhttp.dll` interception, Harmony and `HsJitWarmup`, launch flags, built-in cheats and development tool availability on the host. [Mod loader and tools](game/modding-platform-and-loader.md)
- `data.unity3d`, internal JSON tables, `HsLoc/` localisation, the layout of `StreamingAssets/_Local/`, all five save files and Steam AutoCloud. [Assets and save data](game/data-assets-and-saves.md)
- Calls from `.exe` launch through the end of a shop day, native hooks, competing delegates, Harmony targets by subsystem and 29 bug candidates from decompiled code. [Call tree and patch targets](hooks-and-call-tree.md)
- Independent review of the 29 candidates by `codex` (`gpt-6.3-astra`, `high`). The review records 8 confirmed, 18 partial and 3 false-positive findings. It excludes removed features, examines Proton and vkd3d-proton metrics, and proposes five waves of Harmony fixes. [Bug verification and patch plan](bug-verification-and-fix-plan.md)
