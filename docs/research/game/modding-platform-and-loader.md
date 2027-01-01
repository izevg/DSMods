# Proton, BepInEx and development tools

Depot `5538641` ships a Windows x86-64 build. The game has no native Linux depot. The research host ran it through Steam with `Proton - Experimental` (prefix version `11.0-100`) and used `vkd3d-proton` for Direct3D 12.

## Loader compatibility

### BepInEx 5.4.23.x for Windows x64

Use the Windows x64 build of BepInEx 5.4.23.x with UnityDoorstop 4 (`winhttp.dll`) for Unity 6 (`6000.3.30f1`) Mono under Proton. `DoujinShopSimulator.exe` runs as a Windows PE32+ process inside Wine/Proton.

`objdump -p` confirms that `DoujinShopSimulator.exe` imports `UnityPlayer.dll`, which directly imports `WINHTTP.dll`, `VERSION.dll` and `WINMM.dll`. Doorstop 4's `winhttp.dll` proxy loads when `UnityPlayer.dll` starts.

The 5.4.23.x branch switched to Doorstop 4 and includes fixes for Unity 6 Mono. It works around removed Unity logger callbacks that caused earlier chainloader builds to crash at startup. Use the `doorstop_config.ini` from the 5.4.23.x archive. Doorstop 4 renamed keys in the `[General]` and `[UnityMono]` sections from the 5.4.22 format.

### BepInEx 6 Mono fallback

If Unity `6000.3.30f1` triggers a `PlatformHelper` initialisation error or a MonoMod incompatibility in 5.4.23.x, try BepInEx 6 (`Unity.Mono`, `win-x64`, Bleeding Edge). The game uses Mono, so use the Mono build.

## Launch with Steam Proton

Proton loads Wine's built-in `winhttp.dll` by default. Doorstop needs the DLL next to the executable, and BepInEx writes no log if Doorstop never starts. Set the following Steam launch option for Doujin Shop Simulator (AppID `5538640`).

```bash
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

The `n,b` order tells Wine to try the native `winhttp.dll` (Doorstop 4) in the game directory first and fall back to its built-in library if the file is absent.

### Check loader startup

Extract BepInEx next to `DoujinShopSimulator.exe` and launch through Steam.

1. Check that `BepInEx/config/` contains `BepInEx.cfg`.
2. Check `BepInEx/LogOutput.log` for unhandled chainloader exceptions.
3. Check that `Player.log` in the `compatdata/5538640` prefix reaches `[HsPlayerBoot] Title opened`.

For startup debugging, set `Logging.Console.Enabled = true` or follow `BepInEx/LogOutput.log` with `tail -f` in a Linux terminal if the Windows console is awkward under Proton.

## Patch timing and game startup

### Background JIT warmup

At `BeforeSceneLoad`, `Hshop.Runtime.HsJitWarmup.Start` prepares most game methods on a background thread. `Player.log` records 60,759 of 62,080 methods in 354 ms, with 58 ms spent on game code.

Apply HarmonyX patches in `BaseUnityPlugin.Awake()`, before `BeforeSceneLoad` or as early as the chainloader allows. Waiting for `Start()` or scene load gives the warmup time to run. A patch installed during background `RuntimeHelpers.PrepareMethod` can race with preparation or miss a small method that the JIT already inlined.

`Hshop.Runtime.dll` contains the `-hsJitWarm` flag. If Harmony behaves unexpectedly, check the decompiled `HsJitWarmup.Start` for the exact syntax and behavior, such as whether `-hsJitWarm=0` disables warmup or whether the flag is a toggle.

### Steam initialisation

Decompiling `Hshop.Steam.dll` with `ilspycmd` shows `HsSteam.RequireSteamLaunch = false` in this release. The restart path remains in the assembly (`[HsSteam] not started by Steam: asking Steam to start the game, quitting`), but the false constant lets startup proceed. The assembly also contains `-hsNoSteam` and `-hsSteam` for explicit control over Steamworks.NET initialisation.

### Cheat panel and release guard

The release ships `Hshop.Game.Cheats.dll` with `GameCheats`, `CheatActions`, `CheatPanel` and `CheatScreen`. `CheatPanel.Install` has the `[RuntimeInitializeOnLoadMethod]` attribute, and the assembly contains `-hsCheatsOpen`. The available actions add money, pay Chiyo's debt, open expansions, change the day or time, spawn boxes and control scenes. The `cheats_used` marker may block achievements for a save.

`HsReleaseGuard.Install` in `Hshop.Build.dll` restricts debug tools and IMGUI overlays in the release build. Inspect both `CheatPanel` and `HsReleaseGuard` in ILSpy for their exact activation conditions before trying the flag.

### Launch flags and environment variables

The entries below come from `benchmark.bat`, `play_with_frame_log.bat` and strings in `Hshop.Build.dll`, `Hshop.Runtime.dll`, `Hshop.UI.ViewModels.dll` and `Hshop.Steam.dll`.

- Profiling and performance use `-hsPerf`, `-hsFps`, `-hsFpsLog <path>`, `-perf.out <dir>`, `-hsBootProfile` and `-hsHitchMs`.
- Language and edition use `-hsLang <lang>` (also `HSHOP_LANG`), `-hsEdition` and `-hsDlsite`.
- Rendering and debugging use `-hsDebugUi` (also `HSHOP_DEBUGUI`), `-hsJitWarm`, `-hsNoSteam`, `-hsCheatsOpen`, `-hsContinue`, `-hsMute` and `-hsGpuFallback`.

`Debug.isDebugBuild` and `HsReleaseGuard` may gate some flags in the release build.

## Development tools on the research host

The research host ran Ubuntu 24.04.5 LTS with tools for decompiling assemblies, inspecting assets and building Unity 6 Mono C# mods.

| Tool | Installed version and path | Use |
| --- | --- | --- |
| .NET SDK (`dotnet`) | `8.0.134` with `netstandard-targeting-pack-2.1-8.0` | Build C# mods targeting `netstandard2.1`. |
| `BepInEx.Templates` | `1.4.0` (`bepinex5plugin`, `bep6plugin_unitymono`) | Create BepInEx plugin projects. |
| `ilspycmd` | `9.1.0.7988` (`~/.local/bin/ilspycmd`) | Decompile `Hshop.*.dll` to C#. |
| `mono-utils` (`monodis`) | `6.8.0.105` (`/usr/bin/monodis`) | Disassemble IL and inspect metadata. |
| AssetRipper | `2.1.0` (`/usr/local/bin/AssetRipper` points to `/opt/AssetRipper/AssetRipper.GUI.Free`) | Inspect or export `data.unity3d` (Unity 6000.3), with `--headless` support. |
| UABEAvalonia | `v8` (`/usr/local/bin/UABEAvalonia` points to `/opt/UABEA/UABEAvalonia`) | Inspect or edit individual bundles and TextAssets. |
| 7z (`p7zip-full`) | `23.01` (`/usr/bin/7z`) | Work with archives. |
| `protontricks` and `wine` | `1.10.5` and Wine `9.0` | Diagnose the Proton prefix if needed. |
| Cached BepInEx archive | `v5.4.23.6` (`/opt/modding-cache/BepInEx_win_x64_5.4.23.6.zip`) | Extract the Windows x64 loader into the game directory. |

### Set up a mod project

1. Extract `/opt/modding-cache/BepInEx_win_x64_5.4.23.6.zip` into the game directory, set `WINEDLLOVERRIDES="winhttp=n,b" %command%` in Steam and check `BepInEx/LogOutput.log` as the game reaches the main menu.
2. Use `ilspycmd` to decompile the needed `Hshop.*.dll` assemblies into a Git-ignored working directory. Inspect signatures and patch targets there.
3. Create a project with `dotnet new bepinex5plugin`. Set `<TargetFramework>netstandard2.1</TargetFramework>`, reference `Hshop.*.dll` and `UnityEngine*.dll` with `Private="false"`, and use `BepInEx.AssemblyPublicizer.MSBuild` to access `private` or `internal` members.
