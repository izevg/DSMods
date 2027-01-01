# Platform assemblies

Each mod ships two DLLs targeting `netstandard2.1`. Each arrow points to a dependency.

```text
ZeroDay Plugin ──► ZeroDay Domain ──► ModsBase Domain
       │                                   ▲
       └─────────► ModsBase Runtime ────────┘
```

ZeroDay Plugin also directly references ModsBase Domain. ModsBase Domain holds pure path and resource contracts. ModsBase Runtime hosts registered mods and owns Harmony transactions, resource retirement, UI lifetimes, isolation and verification. BepInEx loads the ModsBase Runtime entry before the ZeroDay entry. Each entry validates the Domain DLL beside it before using it.

ZeroDay registers seven modules in ordinal ID order. CounterGoodsLayout owns checkout placement, CounterTapestry owns the rolled visual, FloorPlanSafeAreas owns floor-plan clearances, NpcRobotAi owns navigation and agent behavior, ProtonPerf owns performance and resource lifetimes, VisibilityUi owns UI and game-state corrections, and VisualRendering owns render-budget and lighting changes. Contexts use their own Domain and shared Base contracts. Composition connects the modules and registers the verification suite.

Rule 4/8 limits each checked directory to four direct files and eight direct directories. [Layout checker](../../scripts/quality/check-rule-4-8.py)

## Package contract

Each standalone archive embeds `manifests/<PackageId>/manifest.json`. The release ships a byte-identical sidecar for each manifest. The manifest includes the mod-manager fields `name`, `version_number`, `website_url`, `description` and `dependencies`. Schema version 1 adds the package ID, plugin GUID, game and loader versions, compatibility and load-order lists, and the sorted list of owned DLL paths and SHA-256 hashes. AllInOne embeds both manifests at the same paths as the standalone archives.

ModsBase and ZeroDay version properties are independent. The 0.2.0 roadmap includes a public SDK and a shorter workflow for building, validating and packaging extensions.

[Architecture specification](modular-refactor-spec.md) · [SDK example](sdk.md) · [Release procedure](release/README.md)
