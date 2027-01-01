# Changelog

## 0.1.0

### Platform and packaging

- Ship ModsBase as the shared BepInEx platform and ZeroDay as a separate plugin. `DojinshiShopMods.sln` builds both mods against locked shipping references. `DojinshiShopMods.Pure.sln` builds and tests the Unity-free domain projects.
- Install and roll back Harmony patches by module owner. Check the ModsBase dependency and reject stale or duplicate assemblies before activating ZeroDay.
- Enforce Rule 4/8, NetArchTest namespace and assembly boundaries, warnings as errors, Roslynator and Meziantou analyzers, CSharpier formatting, and ast-grep rules in the offline checks.
- Run the production ZeroDay patch plans against shipping HarmonyX on Mono in `ShippingMono.Runner`. The runner checks all 95 patched methods along with patch ownership and rollback.
- Use Protocol v2 for isolated Proton verification. The launcher bounds the game process lifetime and validates the profile, suite records, and exit status. The game flushes its log before quitting.
- Require a physically distinct save path for `-hsModSaveDir`. Resolve path identities, reject links or aliases to real saves, and exercise the native save sidecar in integration tests.
- Document the Steam launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%` for loading BepInEx through `winhttp` on Proton.
- Build standalone ModsBase and ZeroDay archives and an AllInOne bundle in dependency order. Verify reproducible binaries, archives, manifests, sidecars, and checksums across two clean builds.
- Gate draft release creation on protected shipping references, release metadata, test receipts, and package checksums.

### Checkout layout and motion

- Widen `FX_RegisterCounter_Body` by 22% with `WidenRegisterCounter`, move the POS, scanner assembly, and receipt printer, and add five degrees to the checkout camera field of view outside cash handling. Restore the owned transforms on scene unload and module teardown.
- Split checkout into zones. Stand `DakimakuraPack`, `Figure`, `FigureLoose`, `Game`, and `TcgBox` upright facing the clerk. Put large flats such as `Doujin` and `Magazine` at the base and pack smaller flats and rolled tapestries above them.
- Settle vertical stacks from the bottom up with `CounterStackSettle` as supports move. `CounterSurface.IsVisibleFromClerk` checks for an exposed clickable strip behind the POS and other occluders.
- Bound `CounterLayoutPlanner` search with a shared work budget and reflow remaining unscanned goods incrementally. In the heavy-basket checks, planner allocations fell from 107-126 MB to 7-55 KB. Four-box setup fell from 1,013 ms to 2.1-2.7 ms, and mixed-basket reflow fell from 185-211 ms to 1.4-2.2 ms.
- Measure the live tabletop and inset its usable edges. The 42-mesh checkout fixture includes the POS, scanner and stand, cash tray, card terminal, `Rack_LOD0` and `RackNotes`, printer, bag stand, and cables. The layout check measured at least 8.1 mm of clearance with zero overlaps.
- Reveal scanned goods vertically by 0.16 m. Remove the previous 12 cm far-edge shift and 12-degree tilt that sent items into customer-side equipment.
- Slide large flats under smaller bagged goods with the three-phase `CounterUnderpassPlanner` and `CounterUnderpassMove`. The measured peak lift fell from 0.61-1.62 m to 9.8 mm. Recheck delayed starts against current poses and launch only validated slides or staged fallbacks. The rapid-scan case kept four legal sheets visible at 100 ms scan intervals.
- Check scan flights and displaced unscanned goods against the rack, sneeze guard, and scanner stand. Use a checked vertical reveal when routing fails, and raise scanned reserve goods from a position above the tabletop.
- Serialize conflicting visual paths per register while keeping sale accounting immediate. Preserve the displayed pose when interrupting a reflow, and guard `CounterMovePath` transitions against stale ownership.
- Filter tabletop candidates by projected bounds before reading vertex and normal arrays. Per scan, the measured read fell from 356,462 vertices (about 8.56 MB) to 7,120 (about 0.17 MB).
- Check visibility incrementally for the items affected by reflow and reuse scan buffers. Warm scans in the Proton/Mono checkout measurements took 2.6-5.1 ms, down from about 44 ms.
- Capture the current Unity pose before tracking a move whose start is delayed. Stage boxed overflow in reserve and clear a blocked scan slot before moving a new item into it.
- Step underpass motion on the same frame clock as the items it moves beneath. Keep supports in place when a retarget would leave a flat suspended.
- Check swept arc clearance at takeoff and landing and preserve it when motions retarget. The checkout verification covered 42 named 60 Hz replays and 600 sweeps, with 263,090 frame samples.
- Balance the Mono evaluation stack in `RegisterHotPathPatch.GuardScanDetails` for `RegisterMode.ScanOne`. The missing-receipt path pops both the closure and the null line before returning.

### Checkout tapestries

- Roll B2 tapestries from a 0.555 x 0.801 m sheet into a 0.270 x 0.044 x 0.044 m scroll on the checkout counter. Build a cylinder with unmirrored `frontUV` artwork and rod end caps.
- Update the checkout `LODGroup` and `BoxCollider` for the roll. Apply 0.044 m stack thickness through `Register.Begin` and `Register.ScanOne` only after staging the matching visual. Restore the original geometry on `UntameOnCounter`, `Abandon`, and native checkout cleanup.
- Recognize the shipping `prod_tapestry` collider at its real 0.555 m width. Read the `PROD_Cover` slot and carry its material property block to the rolled renderer. Include the original trim renderers when checking the shipping `LODGroup`.
- Share meshes by quantized artwork UV in `RolledTapestryMeshCache`. Retain up to 64 entries and share overflow meshes only while they are in use.
- Tolerate floating-point drift in rotated transforms' `lossyScale` so a valid roll keeps its thickness when turned on the counter.
- Capture the original LOD bounds before `SetLODs` and restore them after reinstalling the original renderers.

### Visuals and rendering

- Add `SmoothStockShadows` in `VisualRendering`. Use the URP shadow fade for stock, card racks, props, and customers.
- Add `DarkenNightSky`. Reduce skybox exposure and HDRI contribution as the night palette blends in and restore the original values on teardown.
- Add `IndoorRenderBudget`. Classify the camera against the first floor, annex, second floor, and back bay. Limit indoor punctual-light shadows and reflection update frequency, and rebase the limits when `HsQuality.Current` changes.

### Robot vacuums, staff, and customers

- Make moving `RobotVac` colliders triggers and turn off NavMesh obstacle carving so the robot and nearby characters can pass through each other without a path detour.
- Lower the manual `RobotVac.Toggle` dirt threshold to `0.08f` so a player can start the vacuum on visible stains.
- Block dock movement while its paired robot is away, invalidate the placement preview when that state changes, and check fixture identity before querying for an active robot.
- Recover `RobotVac.Restore` onto its dock floor when the saved position points to another level or the robot state is missing or blank. Recover same-floor positions parked on the second-floor stair lip.
- Fix `StaffAgent` proximity checks and constrain `Unstick` nudges to the current NavMesh level. Revise doorway yielding, skip yielding for departing staff, clear stale job fields in `JobChanged`, and return leftovers to boxes when restocking aborts.
- Fix checkout queue stalls in `CustomerAgent.Watchdog` and `CustomerAgent.Arrived`. Reset false unstick counts and verify arrival at the assigned queue spot.
- Disable person yielding and person blocking for `RobotVac`. Exclude player, staff, customers, and carried child objects from `RobotClearance` probes so passing characters cannot interrupt the route.
- Build a per-floor map at 0.0625 m cell spacing. Require a floor normal of at least 0.98 and support within 0.025 m of the floor height. Exclude stair openings and ramps, erode the walkable area by the 0.18 m chassis radius, and account for fixtures, closed doors, and grounded stock boxes. Held objects do not obstruct the map. Remove the per-shop map on `CleanSystem.OnDestroy`.
- Route `PickTarget`, `PathTo`, and `GoHome` through `RobotRoutePlanner` using multi-goal Dijkstra. Consider each clear stand within the 0.165 m brush reach and break distance ties by cleanable coverage.
- Charge a route timeout only to the selected dirt block. Preserve skip topology revisions when parking so moving a blocking box invalidates the skip, and try a loose-box detour before giving up.
- Steer smoothly through waypoints with pure pursuit. Escape eroded fixture margins in monotonic substeps, keep a clear retreat anchor, and advance return-exhaustion checks only with progress.
- Prewarm floor support in `CleanSystem.Attach` and share a 1.35 ms per-shop frame budget across pending floor rebuilds. Alternate floors, retain manual start intent, and prioritize returning robots while maps rebuild.

### Performance and resource ownership

- Repair the `StockBatcher.Tick` refresh cursor and debounce stale shelf rebuilds with a 0.30 s quiet window and 1.2 s maximum wait.
- Charge `phasePump` to `budgetUsed` and include elapsed work in `StockBatcher.Afford`. A same-tick completion can no longer reopen an overspent frame, and quiet frames can still build oversized shelves.
- Coalesce `StaffAgent.PutOne` updates through `StaffPlacementBurst`. Hold repeated shelf rebuilds within a 1.5 s placement timeout and a 4.8 s burst cap.
- Cache the rack and approach transform for each `StockBox` in `StaffRestock.BoxApproach`. Invalidate the result when the live spot, box position, or rack count changes.
- Reuse indexed buffers and remove LINQ allocations from the `RegisterGoods` scan and reflow paths.
- Pool renderer lists for `RegisterMode.Update` and `Register.DrawGoods` lookups such as `BoundsOf`, `GoodAt`, and `Unseen`. Replace `NextItem` and `Signature` sorting with loops, cache till colliders for `TillAt`, and remove the per-frame prop array from `Pick`.
- Trim one card-art entry per `TcgLibrary.Trim` step. Use a configurable 20 s idle threshold on systems with at least 28 GiB of usable RAM.
- Count active interactive children in `GameInteract.Hook` without allocating a temporary list.
- Reuse a `StringBuilder` in `DepthPcScreen.Refresh` and reuse the cached furniture signature when its inputs have not changed.
- Pool the slot, list, and row buffers in `DepthGame.NextRestock`. Clear them between calls and give nested calls their own buffers.
- Track procedural mesh ownership in `GachaMachine.BuildPile` and retire the meshes through `HsRetire.Later`.
- Track and release post-processing profiles created by `TcgPackOpening.MakeGrade`.

### Visibility, UI, TCG, and saves

- Notify `StockBatcher.ProductChanged` from `SlotPlacer.Detach` so a product that leaves a shelf batch becomes visible at checkout.
- Invoke `OnClose()` for `DialogueScreen` and `CgGalleryScreen` when `HsScreen.HideNow` closes them through a wipe. Unsubscribe the previous `AffectionChanged` handler before rebinding dialogue.
- Clear `HsInput.PadClickHeld` when `HsPadNav.Update` switches back to keyboard and mouse. Restore cursor visibility in `HsPadNav.OnDisable` if pad navigation hid it.
- Keep `GachaSystem.CrowdTurn` from advancing the queue while a customer is waiting at the machine.
- Prevent `CleanSystem.Refuse` from placing a second mop order while one is already ordered or boxed.
- Hold `CleanSystem.DeliverMops` orders while a mop is already in the shop. When delivery proceeds, remove only the order it fulfilled.
- Track load state in `ShopGame.InitSteps` and release it in `ShopGame.OnDestroy`. Use that state in `CleanSystem.Attach`, `GachaSystem.Attach`, and `DepthRunner.Update` without scanning `ShopGame.log`.
- Commit held-stock consumption and promo credit at `TcgCollection.AddPulls`. Refund pre-credit promo failures or cancellations, and serialize active openings through `OpenHeldPack`, `OpenPromo`, and `StartOpening`.
- Check for a missing or null TCG set in `OpenPromo` and `OpenHeldPack` before vanilla consumption. Invalid-set packs remain available when opening cannot proceed.
- Recount same-day sales in `TcgGame.OnGameInit` to restore `priceySoldToday` and update `TcgSingles.SetPriceyOpen` after loading a save.
- Scope `TcgGame` and `TcgPad` to `ShopGame`. Release `TcgBinder` subscriptions on show and hide and guard `TcgGame.FreeCardArt` by owner.
- Remove exact `HsScreen.ScreenChanged` handlers and duplicate screens, `PlacementOverlay`, and `GuidePlate` instances on rebuild. Handle same-root `HsUIRoot` installs and clean up weak references and listeners in `HsUiScale.keeps`, `HsUiScale.FitScreen`, `EyeWipe`, and `HudView`.

### Floor plan and safe areas

- Extend the second-floor landing to x = 5.30. Set the keep-out to x = 5.30-6.40 and y = 5.60-6.90 with `minStage = 1` so aisle repacking still works.
- Align the first-floor `front door` and `street door` keep-outs to x = 1.50-3.10, set the front door depth to y = 0.20-1.40, and trim the `shop front` glass zone to y = 0.20-0.50 with wall handling enabled.

### CustomItems compatibility

- Qualify CustomItems v1.14.1 (`doujinshop.customitems`) against the locked game build and in a live Proton co-installation. Exercise `DepthPcScreen.Refresh` with the provider callbacks in both Harmony patch orders and verify veto, postprocessing, and exact-owner cleanup.
- Keep synthetic provider screens and their lifecycle callbacks working when ZeroDay installs, unloads, and reinstalls its patches.
- Check checkout and rendering with LOD-less figures, multi-submesh procedural keychains, and twin dakimakura packs. Defer unknown formats or unproved geometry to the game or provider and invalidate cached bounds when provider geometry changes.
- Apply the restored daily singles limit to provider card sets. Keep provider stock batches coherent when items detach from their old shelves.
