# Assets, localisation and save data

The game stores packaged Unity assets in `data.unity3d` and loose media and JSON in `StreamingAssets/_Local/`. Plain JSON saves live in the Windows profile inside the Proton prefix.

## Packaged assets

These paths are relative to `DoujinShopSimulator_Data/`.

| File or directory | Size | Format and contents |
| --- | --- | --- |
| `data.unity3d` | 2.11 GB (`2 112 177 524` bytes) | One `UnityFS` archive (`5.x.x` / `6000.3.30f1`) containing the `Boot` and `Shop` scenes, prefabs, 3D models, materials, UI Toolkit UXML/USS and textual `Resources`. |
| `resources.resource` | 31.4 MB (`31 415 808` bytes) | External binary resource stream indexed by `data.unity3d`, typically for audio and raw buffers. |
| `Resources/unity default resources` | 5.7 MB | Built-in Unity assets. |
| `StreamingAssets/APVStreamingAssets/` | 127 MB (18 `.bytes` files) | Baked Adaptive Probe Volumes lighting data. |
| `StreamingAssets/pso/` | 7.2 MB (4 `.gsc` files) | DX12 pipeline state caches (`Direct3D12_{Low,Medium,High,Ultra}.gsc`). |
| `StreamingAssets/build_info.txt` | 163 bytes | Release version, commit, build time and Unity version. |

### JSON loaded from `Resources`

String references in `Hshop.Game.dll`, `Hshop.UI.ViewModels.dll` and `Hshop.Steam*.dll` identify the tables in `data.unity3d`. The game parses them with `MiniJson` in `Hshop.Runtime.dll`.

- The catalogue uses `Hshop/Data/Catalogue/products.json`, `Hshop/Data/products.json` and `Hshop/Data/Figures/figures3d.json`.
- Story and dialogue use `Hshop/Data/Dialogue/events.json`. The startup log records 19 scenes and 5 speakers.
- Tuning and configuration use `hshop_tuning` (referenced as `hshop_tuning.json` in code), `hshop_furniture`, `hshop_floorplan`, `hshop_gacha`, `hshop_staff_candidates`, `hshop_standees` and `hshop_achievements` (`hshop_achievements.json`).
- Edition and censorship settings use `dlsite_edition.json` and `dlsite_mosaic.json`.
- Localisation tables live in `HsLoc/`.

To extract these files offline, use AssetRipper or UABEAvalonia with Unity `6000.3` support. At runtime, use `Resources.Load<TextAsset>` or patch the loaders with Harmony (`CatalogueLoader`, `LocDb`, `GameBootstrap`, `DepthRunner`). Either approach avoids repacking the 2.11 GB `data.unity3d` archive.

## Loose assets

`StreamingAssets/_Local/` holds `1 959` unpacked, unencrypted files (1.2 GB): `1 891` PNGs, `61` JPGs and `7` JSON files.

| Directory | Size and count | Contents |
| --- | --- | --- |
| `Catalogue/` | 832 MB, `1 800` files | 80 product folders (including `doujin_*`, `manga_*` and `dvd_*`) with covers and preview pages `sample_01.png` through `sample_10.png`. |
| `CG/` | 245 MB, `47` files | `cg_library.json` (7.3 KB) indexes scene metadata at 1920x1080, routes and `en`/`ja` titles. Scene directories include `yuzu_bass`, `yuzu_h1`, `yuzu_h2`, `yuzu_h3`, `yuzu_roof` and `yuzu_end_*`. The 5 animated scenes have `rig.json` files (136..214 KB) with 2D bones and vertex meshes for `Hshop.CgAnim`. |
| `PcGames/` | 60 MB, `89` files | 3 built-in PC games, `game_office_secret`, `game_summer_inn` and `game_yukemuri_game`, with `bg_*.jpg` backgrounds and `cg_*.jpg` CG art. |
| `Portraits/` | 15 MB, `23` files | `portraits.json` (5 KB) uses the `hshop.portraits/1` schema, 768x1024 RGBA portraits, a common `face_box` of `[284, 215, 484, 415]` and expression mappings in `cues`. The 3 character folders (`chiyo/`, `kimiko/`, `yuzu/`) contain PNG expression sprites. |

`COMMIT.txt` records an `[HsPictures]` count of 284 products, furniture items and gacha series, plus 83 images for 3 PC games. To replace an image, match the name and resolution expected by the JSON indexes. To add catalogue entries, patch the catalogue tables in memory.

## Localisation

`Hshop.UI.ViewModels.LocDb` and `Hshop.UI.Loc` load the `HsLoc/` tables. Strings in `Hshop.UI.ViewModels.dll` include the language identifiers `en`, `ja`, `zh-Hans` (`schinese`), `zh-Hant` (`tchinese`), `ko`, `ru`, `fr`, `de`, `es` and `pt`. Select a language with the launch argument `-hsLang`, the environment variable `HSHOP_LANG` or the `hs.lang` setting.

For a translation or text override, hook table loading in `LocDb` and merge key overrides from a JSON or TSV file in the mod directory.

## Saves and Steam AutoCloud

The game stores saves as unencrypted, uncompressed JSON under `steamapps/compatdata/5538640/pfx/drive_c/users/steamuser/AppData/LocalLow/Yonekodo Works/Doujin Shop Simulator/`, relative to the Steam library.

The save routine keeps a sibling `.bak` for each state file. Steam AutoCloud syncs all 5 primary JSON files, as recorded in `userdata/120410179/5538640/remotecache.vdf` (`root=12`).

| File | Observed size | Top-level keys |
| --- | ---: | --- |
| `hshop_main.json` | 2.14 MB | `version` (2), `savedAt`, `day`, `minute`, `stage`, `reputation`, `rating`, `ratingVersion`, `seed`, `open`, `closedToday`, `nextReceipt`, `economy`, `market`, `prices`, `orders`, `sales`, `visits`, `reports`, `backlog`, `flags`, `requestsFilled`, `goalMoney`, `goalDay`, `bills`, `shopLevel`, `levelXp`, `expansions`, `unlocks`, `affection`, `seen`, `romance`, `extras`, `shelved`, `loose`, `boxes`, `tools`, `playerPos`, `playerYaw`, `ext`, `customers`, `customersSpawned` |
| `hshop_main.depth.json` | 808 KB | `version`, `layout`, `mainSavedAt`, `day`, `nextId`, `fixtures`, `orders`, `boxes`, `packBacklog`, `staff`, `level`, `upkeep`, `guide`, `slotLines`, `rowLocks`, `restockRows`, `restockPackages`, `flats`, `starterRack`, `interior`, `backBay` |
| `hshop_main.clean.json` | 70 KB | `version`, `floors`, `robots`, `mop`, `mopped`, `vacuumed`, `firstDirt` |
| `hshop_main.gacha.json` | 6.2 KB | `version`, `mainSavedAt`, `seed`, `draws`, `machines`, `orders`, `owned`, `days` |
| `hshop_profile.json` | 6.2 KB | `version` (1), `gallery`, `achievements`, `counters`, `collected` |

`hshop_main.json` has `ext` and `extras` fields. The depth and gacha saves use `mainSavedAt` to check whether they match the main save. Before testing a mod, back up the entire `Doujin Shop Simulator` folder under `LocalLow` locally in case a broken test save overwrites the cloud copy.

### Diagnostic logs

Alongside `Player.log` and `Player-prev.log`, the game writes diagnostic files for crashes and stalls.

- `crash_watch.txt` records the session ID, `exceptions` and `last_exception`.
- `freeze_watch.txt` records the last frame number, uptime, free RAM and `freezes`.
- `last_action.txt` records the last tracked player action and its timestamp.
- `gpu_guard.txt`, `gpu_meshes.txt` and `gpu_trail.txt` record GPU guard state and mesh activity.
