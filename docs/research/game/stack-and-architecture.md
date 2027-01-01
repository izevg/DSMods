# Engine and assembly architecture

Doujin Shop Simulator targets Windows x86-64 with Unity `6000.3.30f1` and Mono. The developer split the game code across 26 `Hshop.*` Assembly Definitions. There is no `Assembly-CSharp.dll`.

## Engine subsystems

| Layer | Build components | Verified details |
| --- | --- | --- |
| Engine core | `DoujinShopSimulator.exe` (667 KB), `UnityPlayer.dll` (36.9 MB) | Unity `6000.3.30f1` (`2fdaaa454674`), `build-guid=c95b352ac47c4f4d8b9edad85a7afb19` |
| Scripting runtime | `MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll` (7.83 MB) | Mono x64 with Boehm GC, `gc-max-time-slice=3` in `boot.config`, profile `netstandard 2.1.0.0` |
| Rendering | `Unity.RenderPipelines.Universal.Runtime.dll`, `D3D12/D3D12Core.dll` | URP over Direct3D 12 (feature level 12.2), `gfx-enable-gfx-jobs=1`, `gfx-threading-mode=6` (`SplitJobs`) |
| Lighting and shaders | `StreamingAssets/APVStreamingAssets/` (127 MB), `StreamingAssets/pso/` (7.2 MB) | Adaptive Probe Volumes (18 `.bytes` files) and 4 prebuilt `GraphicsStateCollection` files (`Direct3D12_{Low,Medium,High,Ultra}.gsc`) |
| Physics and navigation | PhysX 4.1.2 (Multi-Threaded), `Unity.AI.Navigation.dll` | The game builds its NavMesh at runtime (`ShopNavMesh`, 144/145 sources, agent r=0.22). |
| Input | `Unity.InputSystem.dll` (`1.20.0.0`), `Unity.InputSystem.ForUI.dll` | Unity's new Input System (`Windows.Gaming.Input`) with custom `HsInput` / `HsPad` wrappers. |
| UI | `UnityEngine.UIElementsModule.dll`, `Hshop.UI*.dll` | Unity UI Toolkit (`UIElements`) separates views and view models. The game uses `IMGUIModule` for diagnostic overlays. |
| 3D characters | `VRM.dll`, `VRM10.dll`, `UniGLTF.dll`, `MToon.dll`, `VRM10.MToon10.dll`, `FastSpringBone10.dll`, `SpringBoneJobs.dll`, `UniHumanoid.dll`, `VrmLib.dll` | VRM 0.x and VRM 1.0, MToon and MToon10 shaders, and SpringBone computations batched through Jobs. |
| 2D CG animation | `Hshop.CgAnim.dll`, `Unity.2D.Animation.Runtime.dll`, `Unity.2D.IK.Runtime.dll` | Custom 2D mesh deformation based on `rig.json` (bones, vertex mesh and breathing animation). |
| Job compilation | `Unity.Burst.dll`, `Unity.Collections.dll`, `Unity.Mathematics.dll`, `lib_burst_generated.dll` | Unity Burst compiles some Jobs to native code ahead of time. |
| JSON serialisation | `MiniJson` in `Hshop.Runtime.dll`, `UnityEngine.JSONSerializeModule.dll` | The build does not include `Newtonsoft.Json`. |
| Steam | `com.rlabrecque.steamworks.net.dll`, `steam_api64.dll` | Steamworks.NET `2025.164.1`, Steamworks SDK `1.64`, Steam API `10.51.08.25` |

`Managed/` contains `UnityEngine.UI.dll`, `Unity.TextMeshPro.dll` and `Unity.VisualScripting.*` modules. No `Hshop.*` assembly references them. The game UI uses UI Toolkit (`UnityEngine.UIElementsModule`). For windows integrated into the game UI, use `VisualElement`, `UIDocument` and `Hshop.UI`. The game UI has no uGUI Canvas integration.

## Native plugins

These DLLs are under `Plugins/x86_64/`.

| DLL | Size | Role and exports |
| --- | --- | --- |
| `HsGpuDred.dll` | 192 KB | GPU crash diagnostics (D3D12 DRED) and video memory statistics. Exports 7 functions: `HsGpuDred_Ballast`, `HsGpuDred_Mode`, `HsGpuDred_SetSession`, `HsGpuDred_TestDump`, `HsGpuDred_VideoMemory`, `UnityPluginLoad` and `UnityPluginUnload`. |
| `HsPsoGuard.dll` | 176 KB | Guards the D3D12 PSO cache and removes a damaged pipeline library between launches. Exports `HsPsoGuardVersion`, `UnityPluginLoad` and `UnityPluginUnload`. |
| `lib_burst_generated.dll` | 593 KB | Unity Burst AOT output for C# Jobs. |
| `libonigwrap.dll` | 551 KB | Native Oniguruma regular expression wrapper with 8 `onigwrap_*` exports, typically pulled in by Unity/TextCore dependencies. |
| `steam_api64.dll` | 317 KB | Standard Steamworks SDK 1.64 library (`1 054` exports). |

## Game assemblies

`DoujinShopSimulator_Data/Managed/` contains the 26 `Hshop.*.dll` assemblies, with `2 834` types and `18 342` methods in total. All target `netstandard 2.1.0.0` and retain unobfuscated class and method names.

### Infrastructure and runtime

| Assembly | Types | Methods | Role and key types |
| --- | ---: | ---: | --- |
| `Hshop.Runtime.dll` | 204 | 1 362 | World runtime and utilities: `FirstPersonController`, `Carryable`, `CashDrawer`, `StockBatcher`, `StockCovers`, `HsJitWarmup`, `HsJobWorkers`, `HsTimeOfDay` and `MiniJson`. References `Unity.Burst`. |
| `Hshop.Build.dll` | 265 | 1 675 | Startup, graphics, benchmarks and release guards: `HsPlayerBoot`, `HsBootLoader`, `HsQuality`, `HsPsoWarmup`, `HsGpuGuard`, `HsReleaseGuard`, `HsPerfRun`, `HsSmoke` and `HsSoak`. |
| `Hshop.Audio.dll` | 13 | 80 | Audio, voice lines and buses: `HsAudio`, `HsAudioBank`, `HsAudioCue`, `HsVoicePlayer` and `HsMoan`. |
| `Hshop.Characters.dll` | 140 | 665 | 3D character, customer and staff management (`HsStaffPrefabs`). |
| `Hshop.Characters.Vrm.dll` | 6 | 39 | UniVRM integration and SpringBone batching (`HsSpringBoneBatchRuntime`, `HsVrmRest`, `HsSpringBoneHold`). |
| `Hshop.Exterior.dll` | 7 | 55 | Street, shop windows and reflections (`HsGlassReflections`). |
| `Hshop.CgAnim.dll` | 18 | 55 | Animated 2D CG playback (`CgAnimPlayer`, `CgAnimRig`, `rig.json` parsing). |

### Shop simulation

| Assembly | Types | Methods | Role and key types |
| --- | ---: | ---: | --- |
| `Hshop.Game.dll` | 591 | 4 016 | Core simulation and state saves: `GameBootstrap`, `ShopGame`, `Catalogue`, `CatalogueLoader`, `CatalogueHooks`, `BalanceRunner`, `BillBook`, `CheckoutLine`, `StoryRunner` and `ArtGalleryModel`. |
| `Hshop.Game.Depth.dll` | 325 | 2 130 | Floor plan, furniture, shelves, display stock, back room and staff: `DepthRunner`, `FloorPlan`, `FurnitureCatalogData`, `FurnitureShop`, `RestockRows` and `BackRoomBay`. |
| `Hshop.Game.Cleaning.dll` | 30 | 218 | Cleaning, dirt, mops and robot vacuums (`CleanRunner`). |
| `Hshop.Game.Gacha.dll` | 87 | 386 | Gacha machines, figure series and draws (`GachaRunner`). |
| `Hshop.Tcg.dll` | 242 | 1 720 | Trading cards, binders and duel tables (`TcgGame`, `TcgDuelAsk`). |
| `Hshop.Tcg.Duel.dll` | 18 | 65 | Card duel logic with no UI or world dependencies. |
| `Hshop.PcGames.dll` | 56 | 285 | Engine for built-in PC games and visual novels (`PcGameDef`, `PcLibraryHub`). |
| `Hshop.PcGames.Game.dll` | 4 | 27 | Connects the built-in PC games to the shop session (`PcGamesGame`). |
| `Hshop.Cat.dll` | 24 | 156 | Shop cat logic (`HsCatDirector`). |
| `Hshop.Game.Cheats.dll` | 20 | 129 | Built-in cheat panel (`GameCheats`, `CheatActions`, `CheatPanel`, `CheatScreen`). |
| `Hshop.Showcase.dll` | 160 | 953 | Product display mode, automated screenshots, collision and z-fighting checks (`HsShowcase`, `HsStoreShots`, `HsZFightCheck`). References almost all game assemblies. |

### UI and view models

| Assembly | Types | Methods | Role and key types |
| --- | ---: | ---: | --- |
| `Hshop.UI.ViewModels.dll` | 229 | 1 522 | Data contracts between game logic and the UI: `UiHub`, `DepthHub`, `GachaHub`, `PcGamesHub`, `LocDb`, `Lang`, `HsEdition`, `HsInput`, `HsArt` and `IProductView`. |
| `Hshop.UI.dll` | 274 | 2 135 | UI Toolkit screens, themes, scaling, localisation and crash reports: `HsScreen`, `UiKit`, `HsThemes`, `Loc`, `HsSettings`, `CgArtView` and `HsCrashWatch`. |
| `Hshop.UI.Depth.dll` | 58 | 307 | UI for floor plans, furniture and the back room (`DepthUi`). |
| `Hshop.UI.PcGames.dll` | 33 | 206 | UI for the built-in PC and its game catalogue (`PcGamesUi`). |
| `Hshop.UI.Gacha.dll` | 5 | 26 | Gacha machine UI (`GachaUi`). |

### Steam integration

| Assembly | Types | Methods | Role and key types |
| --- | ---: | ---: | --- |
| `Hshop.Steam.Core.dll` | 14 | 67 | Achievement table, counters and sink interface (`AchievementTable`, `AchievementTracker`, `HsAchievements`, `IAchievementSink`). |
| `Hshop.Steam.dll` | 4 | 27 | Steamworks.NET initialisation, Steam relaunch and stat writes (`HsSteam`). |
| `Hshop.Steam.Game.dll` | 7 | 36 | Collects game facts for achievements (`GameFacts`, `HsAchievementsHost`). |

## Dependencies and patch targets

The assembly dependency graph has no cycles.

```text
Hshop.UI.ViewModels  <---  Hshop.Runtime  <---  Hshop.Game  <---  Hshop.Game.Depth / Cleaning / Gacha / Tcg / Cat
        ^                                                                   ^
        |                                                                   |
   Hshop.UI (+ UI.Depth / UI.Gacha / UI.PcGames)                     Hshop.Showcase / Hshop.Steam.Game
```

- Patch `Hshop.Game.dll` and `Hshop.Game.Depth.dll` for economy, pricing, catalogue, events and customer spawning (`CatalogueLoader`, `CatalogueHooks`, `BalanceRunner`, `StoryRunner`, `ShopGame`).
- Patch `Hshop.UI.ViewModels.dll` for localisation, system notifications and data passed to the UI (`LocDb`, `UiHub`, `DepthHub`, `HsArt`).
- `IAchievementSink` separates `Hshop.Steam.Core.dll` from `Hshop.Steam.dll`, so disabling or mocking achievements leaves gameplay intact.

## Startup hooks

`RuntimeInitializeOnLoads.json` records more than a hundred methods with `[RuntimeInitializeOnLoadMethod]`. Timestamps in `Player.log` confirm the startup sequence relevant to mods.

1. During `SubsystemRegistration` (`loadTypes=4`), the game resets static state across assemblies. Hooks include `ResetStatics`, `HsEdition.ResetOnLoad`, `HsAchievements.Boot`, `DepthRunner.Hook` and `TcgGame.Boot`.
2. During `BeforeSceneLoad` (`loadTypes=1`):
   - `HsSteam.Boot` checks whether Steam launched the game.
   - `HsJitWarmup.Start` starts a background compilation thread. It compiles `60 759` of `62 080` methods in 354 ms, including `17 816` game methods in 58 ms.
   - `HsJobWorkers.Init`, `HsGpuGuard.Watch`, `HsCrashWatch.Start`, `HsInput.Install` and `HsPlayerBoot.BeforeScene` run.
   - `DepthUi.Register`, `GachaUi.Register` and `PcGamesUi.Register` register UI screens.
3. During `AfterSceneLoad` (`loadTypes=0`):
   - The game loads `Shop` from `Boot` (~4.88 s) and warms PSOs from `Direct3D12_*.gsc` (~0.95 s).
   - `HsReleaseGuard.Install`, `CheatPanel.Install`, `GameBootstrap.AutoStart`, `DepthRunner.Boot`, `CleanRunner.Boot` and `GachaRunner.Boot` run.
4. The game opens the `Title` menu and `GameBootstrap` preloads the catalogue.
