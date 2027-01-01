# Testing

## Offline checks

| Lane | Command and evidence |
| --- | --- |
| Pure | `./scripts/check-all.sh --pure` builds both Domain projects, runs pure xUnit tests and extracts synthetic packages into disposable install roots. It needs only the local toolchain and NuGet feed. |
| Shipping refs | `./scripts/check-all.sh --shipping-refs /absolute/snapshot` checks the DLL lock, builds Release, runs managed integration and NetArchTest checks, and compares two clean package builds. |
| Shipping Mono | On Linux, the shipping-refs check runs `ShippingMono.Runner` on Mono with the locked BepInEx and Harmony binaries. The runner uses fake install roots to test startup, dependency checks, duplicate or stale assemblies and patch rollback. |
| CustomItems | Set `DOJINSHI_CUSTOMITEMS_DLL` to the locked CustomItems DLL and run `./scripts/check-all.sh --customitems /absolute/snapshot`. Each real provider order runs in a fresh managed test process. |
| Protocol v2 | On Linux, the shipping-refs check also runs log and launcher-control fixtures. Synthetic inputs cover log acceptance, containment, budgets and receipts. |

Use the pinned SDK, CSharpier 1.1.2, ast-grep 0.51.4 and Python 3.10 or later. The default package source is the existing `~/.nuget/packages` cache. Set `DOJINSHI_NUGET_FEED` for a separate local feed and `NUGET_PACKAGES` for a separate writable cache. [SDK pin](../../global.json)

For direct shipping projects, pass `-p:ShippingRefsDir=/absolute/snapshot` or set `DOJINSHI_SHIPPING_REFS`. The build checks the snapshot before resolving game references. Offline workflows use managed harnesses and disposable roots. Unity startup, game behavior, Proton and the named CustomItems co-install are separate lab qualifications.

## CustomItems compatibility

The offline checks passed against the locked managed snapshot for game build 27641592, Unity 6000.3.30f1, BepInEx 5.4.23.6, and shipping `0Harmony` assembly 2.9.0.0. The CustomItems v1.14.1 lock records plugin GUID `doujinshop.customitems`, assembly identity, and SHA-256. [CustomItemsLock.json](../../tests/ZeroDay.IntegrationTests/Compatibility/CustomItemsLock.json)

| Check | Coverage |
| --- | --- |
| `CustomItemsCompatibilityTests` | Runs the shipping furniture refresh wrapper on .NET 8 and HarmonyX with synthetic callbacks in both provider orders. Covers veto, postprocessing, exact-owner unload, reinstall, activation rollback, a synthetic screen ID, and checkout declining an unknown format. |
| `CustomItemsContractTests` | With the locked DLL, verifies plugin metadata and `Store.BeforeFurniture` and `Store.AfterFurniture` registration for `DepthPcScreen.Refresh`. Dispatches the real callbacks on the closed Custom tab with the foreign owner alone and with ZeroDay in both orders. A non-null managed page model drives the shipping signature expression. The test checks the signature value and exact cached string reuse. Each provider order runs in a fresh process in the optional `--customitems` gate. |
| `Compatibility/T9` | Uses managed replay and shipping Harmony wrappers to exercise checkout geometry revision, foreign picking bounds, obstacle revision, and old shelf membership after detach. |
| `ShippingMono.Runner` | Uses locked shipping Harmony on Mono to check patch ownership, rollback, and loader behavior. |

Live Proton qualification passed with CustomItems v1.14.1 on game build 27641592. The live qualification covers loader timing, Custom tab navigation, provider item registration, rendering, checkout, and removal across saves.

Folder names under `BepInEx/plugins/` do not control the Harmony order for `DepthPcScreen.Refresh`. Checkout defers unsupported formats and unproved geometry to the game or item provider. ZeroDay uses rolled tapestry thickness only after staging the matching visual and delays stock rebuilds only when it can establish native batch ownership.
