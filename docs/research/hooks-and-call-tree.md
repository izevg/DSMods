# Doujin Shop Simulator call tree and patch targets

This map covers 26 decompiled `Hshop.*.dll` assemblies and 976 C# files. It traces startup and frame updates, lists built-in extension points and identifies Harmony targets. Section 4 records the original static findings. See the independent review for their final verdicts. [Bug verification and patch plan](bug-verification-and-fix-plan.md)

## 1. Game lifecycle from `.exe` launch to day close

```text
[UnityPlayer and Mono startup]
  |
  +-> [AfterAssembliesLoaded]
  |     Hshop.Build.HsFpsOverlay.HookFrameMarks()
  |
  +-> [BeforeSplashScreen]
  |     Hshop.Build.HsD3D12Passes.Install()               // Disables D3D12 pass merging through URP reflection
  |
  +-> [SubsystemRegistration]
  |     ResetStatics() in all Hshop.* assemblies
  |     Hshop.Build.HsDisplaySettings.BeforeTheScene()    // Mip limit and texture upload buffer
  |     Hshop.Characters.HsSpringBoneFlush.Install()      // Hooks VRM customer spawning
  |     Hshop.Steam.HsAchievements.Boot() + HsAchievementsHost.Boot()
  |     Hshop.Game.Depth.DepthRunner.Hook()               // Subscribes to ShopGame.Initialising
  |     Hshop.Tcg.TcgGame.Boot()                          // Registers TCG with CatalogueHooks, PcApps and ShopGame.Initialized
  |     Hshop.PcGames.PcGamesGame.Boot()                   // Subscribes to ShopGame.Initialized and SaveSystem.Capturing
  |     Hshop.Cat.HsCatDirector.Hook()                     // Subscribes to ShopGame.Initialized
  |
  +-> [BeforeSceneLoad]
  |     Hshop.HsJitWarmup.Start()                         // Prepares methods on a background thread. -hsJitWarm 0 disables it.
  |     Hshop.HsJobWorkers.Init()                         // Sets the Unity Jobs worker limit
  |     Hshop.Build.HsDisplaySettings.Register()          // Applies HsQuality, display settings and FPS cap
  |     Hshop.Build.HsGpuGuard.Watch() + HsPsoGuardLog.Report()
  |     Hshop.Build.HsPlayerBoot.BeforeScene()            // Sets GameBootstrap.Disabled = true until save selection at Title
  |     Hshop.Steam.HsSteam.Boot()                        // SteamAPI.InitEx (RequireSteamLaunch = false)
  |     Hshop.UI.Depth/Gacha/PcGames.*Ui.Register()        // Registers screen installers 201/202/211/221
  |
  +-> [AfterSceneLoad] ("Boot" loads "Shop" additively through HsFirstScene.Begin)
        HsFirstScene.Defer(...) delays all AfterSceneLoad hooks until "Shop" becomes active.
        - HsPlayerBoot.AfterScene() -> starts HsUIRoot, warms PSOs, runs WarmViews and opens UiScreen.Title
        - HsReleaseGuard.Install()  -> hides the old Interactor IMGUI hint overlay without affecting cheats
        - CheatPanel.Install()      -> always installs "HsCheats" with DontDestroyOnLoad (F11 opens it)
        - DepthRunner.Boot() / CleanRunner.Boot() / GachaRunner.Boot() -> subsystem fallback runners

[Player selects New Game or Continue on Title]
  |
  +-> PreGameFlow.StartBoot() -> HsPlayerBoot.BootUnderLoader(load)
        |
        +-> GameBootstrap.BootSteps(load, options)
              1. GameConfig.Load() + LoadCatalogue(): CatalogueLoader.Parse -> CatalogueHooks.Apply -> DlsiteCut
              2. LoadTuning() -> GameTuning.Apply()
              3. load.ToState(...) or GameState.NewGame(...)
              4. Creates GameObject "ShopGame" with GameHud, GameInput, GameAudio, StoryRunner, StaffTalk and RomanceRunner
              5. ShopGame.InitSteps(cfg, st, load):
                   - ApplyStage(st.stage) -> ShopNavMesh.Rebuild() -> BoxUpOrphanedStock()
                   - Register / Tills / GameInteract.Install / ExpansionGates / PlayerRescue / PriceTags / RowHints
                   - [Event] ShopGame.Initialising(g, load)
                       `-> DepthGame.Attach(g, load != null)  // Shelves, furniture, back room, staff, .depth.json
                   - SaveSystem.ApplyWorldSteps(g, load)       // Or the new-game layout
                   - [Event] ShopGame.Initialized(g, load)
                       +-> TcgGame.OnGameInit                  // Cards, duel tables, displays (ext "tcg")
                       +-> PcGamesGame.OnGameInit              // Built-in PC games (ext "pcgames")
                       +-> HsCatDirector.OnGame                // Shop cat
                       +-> HsAchievementsHost.OnGameInit       // Achievement tracker
              6. Deferred attachment after StockLoading, in order through HsLoadTurn.Take():
                   - CleanRunner.Update() -> CleanSystem.Attach(g, depth)   // Dirt, mop, robots (.clean.json)
                   - GachaRunner.Update() -> GachaSystem.Attach(g, depth)   // Gacha machines, street traffic (.gacha.json)

[Frame loop during an active day]
  ShopGame.Update()
    |- DropStaleHolds()                         // Clears stale WorldPause and clock holds ("story"/"menu") once per second
    |- state.clock.Advance(dt)                  // Game minutes -> HourPassed / DayTimeUp
    |- DeliverDue()                             // Delivers orders and processes the box backlog
    |- LostItems.Tick / StuckHint.Tick / PlayerRescue.Tick
    |- UpdateSpawning() -> CustomerAgent.Spawn()
    `- TimeUp with an empty shop -> EndDay()
  DepthGame.Update() -> 10 phases (stock -> deliveries -> placement -> guide -> staff -> upkeep -> slot lines -> saves -> keys -> frame)
  CleanSystem.Update() / LateUpdate()           // Customer footprints, RobotVac.Tick, mopping
  GachaSystem.Update()                          // Gacha deliveries, pedestrians, save polling
  TcgGame.Update() + TcgTables.Update()           // Binder and pack hotkeys, duelist spawning
  CustomerAgent.Update()                        // FSM: Enter -> ToBrowse -> Browse -> ToQueue -> Queue -> Counter -> Leave
  StaffAgent.Tick()                             // FSM: Cashier / Restocker / Greeter / GoingHome
  HsUIRoot.Update()                             // UI Toolkit screen stack, Back(), GuardPauseScreens()
  HsPadNav.Update() / LateUpdate()               // Gamepad navigation and virtual cursor

[End of day, save and next morning]
  ShopGame.EndDay()
    |- StoryRunner.Fire("close") -> if a story scene is due, sets deferredEndDay = true and waits for StoryRunner.End()
    |- Removes customers, returns their baskets and clears registers
    |- GameState.EndDay() -> ProcessBills() -> payroll -> DayReport -> [Event] GameState.DayEnded
    |- SaveSystem.Save(g, slot)
    |    |- LostItems.RescueAll(g)
    |    |- SaveSystem.Capture(g) -> [Event] SaveSystem.Capturing(g, saveData)  // Tcg, PcGames, Achievements
    |    |- [Event] SaveSystem.Writing(g, slot, stamp)                          // DepthSaves, GachaSystem
    |    |- SaveFiles.WriteAtomic(hshop_main.json)
    |    `- [Event] SaveSystem.Saved(g, slot)                                   // CleanSystem, DepthSaves.Prime
    `- [Event] ShopGame.DayClosed(report)
  ShopGame.NextMorning() -> state.StartNextDay() -> [Events] DayStarted, StoryEvent("on_day:N") -> DeliverDue()
```

## 2. Built-in extension points

The game exposes dozens of static events, lists and delegates. Lists and events allow several mods to register callbacks. Assigning a single `Func` or `Action` can overwrite another owner's callback.

### Lists and events

| Hook | Assembly | Use |
| --- | --- | --- |
| `ShopGame.Initialising` / `ShopGame.Initialized` | `Hshop.Game` | Attach during session startup or load. `Initialising` runs before the world layout and `Initialized` runs after it. |
| `ShopGame.DayClosed`, `GameState.Sold`, `DayStarted`, `DayEnded`, `StoryEvent` | `Hshop.Game` | Handle sales, day transitions and story events. |
| `ShopGame.ModalHolds`, `ControlGuard.TimeStops`, `ControlGuard.ControlsOff` | `Hshop.Game` | Hold input or time while a mod screen is open. |
| `CatalogueHooks.Extenders` (`List<Action<Catalogue>>`) | `Hshop.Game` | Add or edit catalogue products on load through the built-in extension point. |
| `EconomySim.Extensions` (`List<ISimExtension>`) | `Hshop.Game` | Hook morning and evening simulation ticks for the economy and customers. |
| `SaveSystem.Capturing`, `SaveSystem.Writing`, `SaveSystem.Saved` | `Hshop.Game` | Save mod data with `saveData.SetExt("my_mod", json)` in `hshop_main.json` or in a sidecar file. |
| `UiHub.Nav.ScreenChanged`, `UiHub.Changed`, `UiHub.WorldEscOwners`, `UiHub.FullViews` | `Hshop.UI.ViewModels` | Track screens, intercept `Esc` and register full-screen views. |
| `PcApps.AddExtra(App, Func<bool>, Func<bool>)` | `Hshop.UI` | Add an app icon to the in-game PC desktop. |
| `InfoPopupUi.Show(...)`, `HsSpeech.Say(...)`, `IHudModel.ToastRaised` | `Hshop.UI.ViewModels` | Display built-in popups, dialogue and HUD toasts. |
| `HsPadNav.Roots` / `HsPadNav.RootScreens` | `Hshop.UI` | Add a custom UI Toolkit root to gamepad navigation. |
| `GuideBook.ExtraNotes` / `GuideBook.QuietNotes` | `Hshop.Game.Depth` | Add notes to the in-game guide. |
| `FixtureRegistry.Joined` | `Hshop.Game.Depth` | Detect new furniture or furniture already in the scene. |
| `Romance.Extras` | `Hshop.Game` | Add a conversation menu item for Yuzu. |
| `PcMiniGames.Register(kind, factory)` | `Hshop.PcGames` | Register a minigame for the in-game PC. |
| `Loc.Changed`, `LocDb.Missed` | `Hshop.UI` / `ViewModels` | React to language changes and intercept missing translations. |
| `HsAudio.Played` | `Hshop.Audio` | Track playback by audio key. |
| `HsAchievements.Sink` / `AchSignals.Raised` | `Hshop.Steam.Core` | Substitute the achievement sink or raise signals. |
| `CustomerFactory.VrmSpawned` | `Hshop.Characters` | Process VRM customers after spawning. |

### Delegate conflicts and subscriber failures

1. `Hshop.Tcg.TcgTables.Update()` checks `CustomerAgent.SideTrip != SideTrip` each frame. If a mod wraps `CustomerAgent.SideTrip` around the TCG callback, the next frame can wrap the mod back into the same chain and throw `StackOverflowException`. Patch `CustomerAgent.NextPoint()` with Harmony for customer side trips.
2. Four subsystems maintain the `Interactor.Override` chain (`CleanHook` -> `DepthHook` -> `GachaHook` -> `TcgTables` -> `TcgCaseHook`). Removing callbacks out of order breaks the chain. Use a Harmony patch on `Hshop.Interactor.Update()` or `Finish()`.
3. `CleanSystem` owns `FurnitureShop.Refuse` and `PlacementController.ExtraRule`. Overwriting them breaks mop and vacuum dock placement rules.
4. `DepthGame` uses `SaveSystem.SkipShelved` to exclude stock on its shelves from the main save.
5. `ShopGame.Initialized`, `ShopGame.DayClosed`, `SaveSystem.Capturing`, `SaveSystem.Saved`, `GameState.DayEnded`, `GameState.DayStarted` and `GameState.StoryEvent` invoke subscribers without `try/catch`. An unhandled mod exception stops later subscribers and can interrupt saving.

## 3. Harmony targets by subsystem
### Startup, JIT and rendering

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Runtime`: `Hshop.HsJitWarmup.Start()` / `Run()` | Background JIT warmup for `Hshop.*` methods at `BeforeSceneLoad`. Use `-hsJitWarm 0` if warmup interferes with early Harmony patches. |
| `Hshop.Build`: `Hshop.Build.HsQuality.Apply(QualityPreset)` / `Ssao(...)` / `ApplyScale()` | Graphics presets, MSAA/SMAA, shadows, SSAO and render scale. Uses URP reflection that depends on field names. |
| `Hshop.Build`: `Hshop.Build.HsGpuGuard.LowerPreset()` / `HsPsoGuardLog.Report()` | Lowers the preset after GPU failures and removes `dx12_pso_cache_lib.bin` under D3D12/vkd3d-proton. |
| `Hshop.Build`: `Hshop.Build.HsRenderBudget.LateUpdate()` / `Lights(...)` / `Stock(...)` | Disables shadows, lights and distant stock dynamically to maintain FPS. |
| `Hshop.Build`: `Hshop.Build.HsMenuFrameCap.LateUpdate()` | Caps FPS in menus and while the window is minimised. |
| `Hshop.Build`: `Hshop.Build.HsReleaseGuard.Install()` / `Hide()` | Hides the old IMGUI hint overlay for `Interactor`. `-hsDebugUi` disables this guard. |
| `Hshop.Runtime`: `Hshop.StockBatcher.Tick()` / `Batch.Levels()` / `Batch.Eligible(Product)` / `Batch.CancelLod0()` | Batches shelf stock meshes and switches LOD0/1/2. This path contains the disappearing-stock issues. |
| `Hshop.Runtime`: `Hshop.StockCovers.AtRisk(...)` / `Note(...)` | Uses `Texture2DArray` for covers and disables arrays on AMD/RADV. `-hsCovers array` overrides that choice. |
| `Hshop.Runtime`: `Hshop.Product.Apply()` / `Make(...)` / `CoverMaterial(...)` | Creates and caches product cover materials. |
| `Hshop.Runtime`: `Hshop.HsRetire.Later(Object)` / `Reap(bool)` | Defers GPU mesh retirement. |
| `Hshop.Exterior`: `Hshop.Exterior.HsGlassReflections.Update()` / `CaptureFace()` | Captures the shop window reflection cubemap. A render error delays menu startup by 3 s. |

### Player movement, held items and shop time

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Runtime`: `Hshop.FirstPersonController.Update()` / `NoWayThrough(Vector3)` / `SafetyNet()` / `Teleport(Vector3)` | Walking and running speed, collision response at walls and collider seams (`NoWayThrough`), and recovery below the floor. |
| `Hshop.Runtime`: `Hshop.Interactor.Update()` / `Look(...)` / `Finish()` | Interaction ray distance, object focus and E/LMB/Q interception. |
| `Hshop.Runtime`: `Hshop.Carryable.Pickup(...)` / `Drop(...)` / `PlaceAt(...)` / `Follow()` | Pickup, throw, placement and smoothing for held items and boxes. |
| `Hshop.Game`: `Hshop.Game.GameClock.AdvanceMinutes(float)` | Game clock rate and time holds. |
| `Hshop.Game`: `Hshop.Game.ShopGame.DropStaleHolds()` / `EndDay()` / `NextMorning()` / `ApplyStage(int)` | Clears stale pauses and clock holds, closes the day, starts the next morning and applies shop expansions. |
| `Hshop.Game`: `Hshop.Game.LostItems.Tick(ShopGame)` / `RescueAll(ShopGame)` | Recovers fallen items. Skips tools (`Carryable.Kind.Tool`). |
| `Hshop.Game`: `Hshop.Game.ControlGuard.Watch()` / `Tick()` | Watchdog for player controls and `Time.timeScale`. |

### Economy, catalogue, orders and shelves

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Game`: `Hshop.Game.Economy.Book(int, LedgerCategory, string, int, int)` | Central entry point for debits and credits. |
| `Hshop.Game`: `Hshop.Game.Market.MarketPrice(CatalogueItem)` / `Wholesale(CatalogueItem)` / `NewDay(...)` | Market and wholesale prices, trends, `hotTag` and hype. |
| `Hshop.Game`: `Hshop.Game.PriceBook.Set(string, int)` / `Clamp(int)` | Manual prices and price limits. |
| `Hshop.Game`: `Hshop.Game.GameState.ProcessBills()` / `PayBills(int)` / `RecordSale(Receipt, string)` / `BuyExpansion(...)` / `PayDebt(...)` | Rent, penalties, XP, expansion purchases and Chiyo's debt. |
| `Hshop.Game`: `Hshop.Game.ShopRating.Stars(...)` / `ShopLevelCurve.LevelFor(long)` | Shop star rating and level progression. |
| `Hshop.Game`: `Hshop.Game.GameBootstrap.LoadCatalogue(GameConfig)` / `CatalogueLoader.Parse(...)` / `Catalogue.Hide(string)` | Loads, filters and hides catalogue products. |
| `Hshop.Game`: `Hshop.Game.OrderBook.Validate(...)` / `Price(...)` / `Place(...)` / `TakeArrived()` | Order validation (200-unit cap), pricing and delivery. |
| `Hshop.Game`: `Hshop.Game.BoxPacker.BoxCapacity(CatalogueItem)` / `Pack(...)` | Box capacity and packing. |
| `Hshop.Game`: `Hshop.Game.SlotPlacer.FindSpot(...)` / `Put(...)` / `TryPlace(...)` / `ShopGame.ZoneRefusal(...)` | Shelf placement and restrictions on 18+ goods in open areas. |

### Customers, queues and checkout

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Game`: `Hshop.Game.ShopGame.UpdateSpawning(float)` / `SpawnCustomer(...)` / `SpawnPair(...)` | Customer spawn rate and mix. |
| `Hshop.Game`: `Hshop.Game.DemandModel.Roll(...)` / `Appeal(...)` / `PriceFactor(...)` / `BuyChance(...)` / `ScareChance(...)` | Budgets, price sensitivity, purchase chance and chance of deterring a customer. |
| `Hshop.Game`: `Hshop.Game.CustomerAgent.NextPoint()` / `Evaluate()` / `Take(...)` / `ImpulseBuy()` | Shelf selection, product evaluation and adding goods to baskets. |
| `Hshop.Game`: `Hshop.Game.CustomerAgent.Watchdog(float)` / `Arrived(float)` / `RecoverOffMesh(float)` | Stall recovery and customer navigation. |
| `Hshop.Game`: `Hshop.Game.CustomerAgent.ClaimQueue(bool)` / `MoveUpQueue()` / `ChangesTill()` / `LeftAlone(...)` / `GiveUp()` | Queuing, register changes and customer patience. |
| `Hshop.Game`: `Hshop.Game.Tills.Choose(...)` / `Change(...)` / `Add(...)` | Balances demand between the first and second registers. |
| `Hshop.Game`: `Hshop.Game.Register.Begin(...)` / `Scan(...)` / `CustomerPays(...)` / `GiveChange(...)` / `ConfirmChange()` / `ApproveCard()` / `Bag()` / `Complete()` / `Clear(...)` | Checkout from placing and scanning goods through payment, change, bagging and receipt. |
| `Hshop.Game`: `Hshop.Game.RegisterMode.Enter(...)` / `GiveChangeOver()` / `HandOver()` / `FinishHandOver(bool)` | Manual cashier mode, camera and exact-change validation. |

### Furniture, floor plans, stockroom and staff

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Game.Depth`: `FloorPlan.Parse(...)` / `FurnitureCatalog.Parse(...)` / `FurnitureShop.CanBuy(...)` / `BuyNow(...)` | Floor zones, furniture catalogue, limits and purchases. |
| `Hshop.Game.Depth`: `PlacementRules.Check(...)` / `PlacementController.WorldBlocks(...)` / `Confirm()` / `Connectivity.Build(...)` | Furniture placement rules for aisles, overlaps, 18+ zones and connectivity. |
| `Hshop.Game.Depth`: `DepthGame.LockRow(...)` / `NextRestock(...)` / `MoveFixture(...)` / `SellFixture(...)` / `DeliverFurniture()` | Reserves rows for products, selects restock tasks and moves or sells furniture. |
| `Hshop.Game.Depth`: `RestockPlanner.Plan(...)` / `MinTrip(...)` / `StockLedger.Source(...)` | Restock priorities and selection of boxes from storage. |
| `Hshop.Game.Depth`: `StorageRack.Store(...)` / `UpkeepSystem.Classify(...)` / `ThrowAway()` / `Flatten(...)` | Stockroom racks, waste disposal and flattening boxes. |
| `Hshop.Game.Depth`: `StaffRoster.CanHire(...)` / `ApplyPayroll(...)` / `StaffTraining.Speed(...)` / `SaleSeconds(...)` | Hiring, payroll, training and work speeds. |
| `Hshop.Game.Depth`: `StaffSystem.Tick(float)` / `RowBusy(...)` / `BoxBusy(...)` / `StaffTills.Assign()` | Assigns tills and reserves shelves or boxes for individual employees. |
| `Hshop.Game.Depth`: `StaffAgent.Tick()` / `Cashier(float)` / `Restocker(float)` / `Arrived(float)` / `Unstick(...)` / `GiveWayAtDoor(float)` / `StepAside(float)` / `PutOne(...)` / `ReturnLeftovers()` | Staff AI, including the stall and teleport paths. |

### Cleaning and the shop cat

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Game.Cleaning`: `CleanSystem.Attach(...)` / `Walked(...)` / `Judge()` / `DeliverMops()` / `MopUpkeep(float)` | Dirt accumulation, rating penalties, mop delivery and lost mops. |
| `Hshop.Game.Cleaning`: `DirtRules.Penalty(float)` / `DirtGrid.Add(...)` / `CleanSweep(...)` | Dirt penalty formula and dirt grid. |
| `Hshop.Game.Cleaning`: `RobotVac.Tick(float)` / `Toggle()` / `GoHome()` / `PickTarget(float)` / `Drive(...)` / `Wipe(float)` | Robot vacuum behavior, startup thresholds and navigation. |
| `Hshop.Cat`: `HsCatDirector.Update()` / `HsCatFloors.Inside(...)` / `HsShopCat.WanderLoop()` / `Intro(...)` / `Pet()` | Cat spawning, room routes and interaction. |

### TCG, gacha, PC games and other subsystems

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.Tcg`: `TcgSet.OpenPack(Random)` / `SingleValue(TcgPull)` / `TcgGame.StartOpening(...)` / `OnSold(Receipt)` / `StartDuel(...)` / `TcgTables.Take(...)` / `TcgPackOpening.Begin(...)` | Card drop rates, singles prices, daily limit (3 expensive cards per day), opening animation and duelist spawning. |
| `Hshop.Tcg.Duel`: `DuelMatch.Apply(DuelMove)` / `Clash()` / `DuelRules.Validate(...)` / `DuelAi.Choose(...)` / `Plan(...)` | Card-duel rules and AI heuristics. |
| `Hshop.Game.Gacha`: `GachaRules.Draw(...)` / `GachaShop.Order(...)` / `Load(...)` / `Turn(...)` / `GachaSystem.PlayerTurn(...)` / `CrowdTurn(...)` / `GachaMachine.BuildPile(...)` / `GachaCrowd.Tick(float)` | Gacha drops, box orders, machine loading, player/NPC turns and street traffic. |
| `Hshop.PcGames`: `PcGamesGame.Acquire(...)` / `PcGameDef.Load(string)` / `PcVnPlayer.Enter(...)` / `Choose(int)` / `Restore(...)` / `Match3Game.Resolve(...)` | Built-in visual novels, VN saves, match-three and CG unlocks. |
| `Hshop.Game`: `StoryRunner.Fire(string)` / `End()` / `StoryDirector.Requires(...)` / `ScenePlayer.Goto(int)` / `Romance.Judge(...)` / `RomanceRunner.HandleScene(...)` | Story scene conditions and playback, Yuzu's romance and the gallery. |
| `Hshop.Characters*`: `CustomerFactory.Checked(...)` / `HsVrmRest.LateUpdate()` / `HsSpringBoneBatchRuntime.Process(float)` / `Carry(...)` / `HsHairSpring.Step(float)` | VRM characters, SpringBone and hair physics. |
| `Hshop.Audio`: `HsAudio.Play(...)` / `HsAudioBank.TryGet(...)` / `HsVoice.PlayLine(...)` / `SetMoan(HsMoan)` | Replaces sounds, dialogue and voice effects. |
| `Hshop.Game.Cheats`: `CheatPanel.Update()` / `GameCheats.Mark(GameState)` / `CheatActions.*` | Built-in F11 panel. Only `HsAchievementsHost.Blocked` enforces the `cheats_used` flag. |
| `Hshop.Steam*`: `HsAchievementsHost.Blocked(GameState)` / `Evaluate()` / `GameFacts.Get(string)` | Steam achievement conditions and unlocks, including removal of the `cheats_used` block. |

### UI, input, saves and monitoring

| Assembly and method | Behavior |
| --- | --- |
| `Hshop.UI`: `HsUIRoot.Build()` / `Create(UiScreen)` / `Open(UiScreen)` / `Close(UiScreen)` / `Back()` / `GuardPauseScreens()` | UI Toolkit screen stack, mod screen insertion and wipe-screen teardown. |
| `Hshop.UI` / `ViewModels`: `LocDb.Load(Lang)` / `Text(...)` / `Loc.T(string)` / `Loc.AddFontSheet(...)` | Translation and font overrides. The game currently loads from `Resources/HsLoc/` only. |
| `Hshop.UI` / `ViewModels`: `HsInput.Where()` / `HsKeys.Set(...)` / `PadSave()` / `HsPadNav.Update()` / `ClickAt(...)` / `OnDisable()` | Input, keyboard and gamepad bindings, and virtual cursor. |
| `Hshop.UI`: `HsConfirm.Show(...)` / `HudView.PushToast(...)` / `HsUiScale.Apply(...)` / `HsThemes.Apply(...)` | Confirmation dialogs, toasts, UI scaling and themes. |
| `Hshop.UI.ViewModels`: `HsArt.Portrait(...)` / `Cg(...)` / `HsEdition.Resolve(...)` / `HsDlsiteCut.*` | Replaces art and portraits from `_Local` and handles rules for censorship and removed content. |
| `Hshop.UI` / `ViewModels`: `HsCrashWatch.Active(...)` / `HsFreezeWatch.Start(...)` | Suppresses false Sentry crash reports and Win32 watchdog alerts (5 s) during mod development. |
| `Hshop.Game` / `Depth` / `Cleaning` / `Gacha`: `SaveSystem.Save(...)` / `Capture(...)` / `ApplyWorldSteps(...)` / `DepthSaves.ReadForLoad()` / `CleanSystem.OnSaved(...)` / `GachaSystem.ReadSave()` | Reads, writes and migrates all 5 JSON saves. |

### Register a UI Toolkit screen

`HsUIRoot` has no public `RegisterScreen` method. Built-in modules (`DepthUi`, `GachaUi`, `PcGamesUi`, `CheatPanel`) access the private `HsUIRoot.screens` dictionary through reflection. They add an `HsScreen` subclass under an unused `UiScreen` ID and add `screen.Root` to `ui.ScreenLayer`. The game reserves `1..14`, `201`, `202`, `211`, `221` and `231`. Mod IDs can start at `500+`. Use `UiKit` factories and the classes `hs-btn`, `hs-btn--primary` and `pad-target` for screen elements.

## 4. Bug candidates from static analysis

The original inspection identified these paths in decompiled C#. A path in the code does not establish that players can reach it or that it causes the reported symptom. The independent review records those distinctions for all 29 candidates. [Verification and acceptance tests](bug-verification-and-fix-plan.md#saves-and-day-transitions)

### Saves and progression

1. `SaveSystem.Capture` (`Hshop.Game/SaveSystem.cs`) records `PriceGun` and `BoxCutter` positions in `SaveData.tools`. No code reads the field. `LostItems.cs` skips `Carryable.Kind.Tool` and `UpkeepSystem.ThrowAway()` (`Hshop.Game.Depth/UpkeepSystem.cs`) can discard a tool permanently.
2. `ShopGame.DropStaleHolds()` clears `"story"` and `"menu"` but leaves `"scene_wait"`. The initial finding flagged a permanent clock hold if `StoryRunner` is destroyed or `StoryRunner.HoldScenes` stalls. `StoryRunner.OnDestroy` does not release the hold.
3. If a story scene defers `EndDay()` and it returns `null`, `NextMorning()` (`Hshop.Game/ShopGame.cs`) ignores the result, clears `pendingReport` and starts the next day without a report or autosave.
4. `CleanSystem.Attach`, `GachaSystem.Attach` and the fallback in `DepthRunner.Update` check `g.log.Any(l => l.text.StartsWith("Loaded day"))`. The original candidate linked a cleared or translated log to empty `.clean.json` and `.gacha.json` state.
5. `DepthSaves.PathFor`, `CleanSystem.PathFor` and `GachaSystem.PathFor` use `.Replace(".json", ...)` across the whole path. `GachaSystem.SaveTick` can rewrite `.gacha.json` without updating `mainSavedAt`, and `DepthSaves.ReadForLoad` can load an old sidecar with a mismatched stamp.
6. If `SaveSystem.ApplyWorldSteps` finds a shelf but `!slot.Accepts(product.Format)`, `PutSlot` uses `DestroyImmediate` and loses the item instead of sending it through `BoxUp`.
7. `TcgGame.OpenHeldPack` and `OpenPromo` (`Hshop.Tcg/TcgGame.cs`) remove the held pack or debit the promo before `StartOpening()`. If it returns `false`, the pack is lost.
8. `TcgDuelTable.OnDestroy` skips the `done` callback. The original finding flagged an interrupted duel leaving `Time.timeScale = 0f` and `SetModal(true)`.
9. `DialogueScreen.HandleBack()` always returns `true`. The candidate assumed the player would remain stuck if the model never set `m.Finished = true`.

### Staff, customers, checkout and robot vacuums

10. `StaffAgent.Arrived()` (`Hshop.Game.Depth/StaffAgent.cs`) returns `true` for `NavMeshPathStatus.PathInvalid`. Staff can open boxes and place goods from across the shop.
11. After 6 seconds stuck, `StaffAgent.Unstick()` calls `agent.Warp(target)` directly. The candidate flagged warps through walls or locked doors.
12. `StaffAgent.GiveWayAtDoor()` resets its timer at 8 seconds and can start another 8-second wait on the next frame. This check precedes `if (Leaving)`, so leaving staff can also get stuck at a door.
13. `StaffAgent.JobChanged()` leaves `fromBox`, `onSale` and `openedDoors` set. `Restocker` counts `StaffRecycled(1)` before checking shelf capacity, and leftovers later spawn a new box.
14. `RobotVac.Toggle()` (`Hshop.Game.Cleaning/RobotVac.cs`) starts at dirt `>= 0.02f`. At `ExitPoint` it needs `>= 0.08f` or returns immediately. If `PathTo` fails, `GoHome()` and `ScriptTo()` can drive straight through walls and shelves.
15. In `CustomerAgent.cs`, `Watchdog` stops trying to recover from `ToQueue` after `unstick == 3`. `Arrived` returns `true` after 3 s even far from the target. `ToSave` reads `register.IsSecond` without a null check and omits basket items without the expected parent. `Tills.Change` lacks a `register.head != null` check.
16. In `Register.cs` and `RegisterMode.cs`, `Register.Clear` throws if `item.product == null` and leaves the `BagSequence` coroutine running. `Register.ConfirmChange` can run with `Session == null`. `Register.Complete` fires `state.Sold` before writing `LastReceipt`. `RegisterMode.GiveChangeOver` blocks overpayment and underpayment, so `Over` and `Short` are unreachable. `RegisterMode.OnDestroy` leaves the camera and FOV changed.
17. `Catalogue.Hide(id)` leaves the entry in `byId`. `OrderBook.Validate` and `Price` omit a `line.qty < 0` check, so a negative line can lower the order price. `GameState.PayBills` uses `break` on an unaffordable bill and skips later bills. `GachaShop.Order` multiplies without guarding against `int` overflow.
18. `DuelAi.Plan` (`Hshop.Tcg.Duel/DuelAi.cs`) uses `j = lastSlot + 1`, which prevents placing the higher card on the left and the lower card on the right. `GachaSystem.CrowdTurn` omits the `m.waiting != null` check, so an NPC can turn the machine while a player's capsule is pending. `CleanSystem.DeliverMops` removes an extra paid mop box without a refund.

### UI, input and audio

19. For wipe screens (`DialogueScreen`, `CgGalleryScreen`) with `UseWipe == true`, `HsUIRoot.Close()` takes `HideBehindEye -> HideNow -> OnHidden` and skips `OnClose()`. The candidate flagged duplicate `AffectionChanged` subscriptions, skipped calls to `HsVoice.StopLine()` and `HsVoice.SetMoan(Off)`, and retained `CgArtView` instances.
20. `HsPadNav.Update()` returns before clearing `HsInput.PadClickHeld` if the player moves the mouse with the gamepad button held. `HsPadNav.OnDisable()` does not set `Cursor.visible = true`.
21. If `HostOf(from) == null`, `HsConfirm.Show()` calls `s.OnOk()` without a visible confirmation. A new popup can close the previous one without calling `OnCancel`.
22. `HsKeys.Set()` omits `FixedClash`, allowing Esc/LMB/RMB to be rebound. `PadSave()` omits `PlayerPrefs.Save()`.
23. If `cues` contains `null` or a duplicate `id`, `HsAudioBank` rebuilds `_map` on every playback.

### Rendering, physics and resource lifetimes

24. `StockBatcher.cs` can leave gaps in shelf visibility. `Batch.Levels()` puts empty `Renderer[]` arrays into the `LODGroup`, which can hide goods where LOD2 is missing. `Tick()` uses `list.RemoveAt(refreshCursor)` without decrementing the cursor, so it skips the next batch. `CancelLod0()` calls `Destroy` directly and bypasses `HsRetire.Later`.
25. `StockCovers.AtRisk()` disables `Texture2DArray` covers on AMD/RADV. The initial finding described the rule as disabling arrays on all GPUs except NVIDIA and Intel. `-hsCovers array` can force arrays.
26. The initial resource-lifetime findings cover these paths.
    - `Product.Cache` (`Hshop.Runtime/Product.cs`) keeps materials with `HideFlags.DontSave` without cleanup.
    - `HsRetire.Later` counts bytes only for `Mesh` and omits `Texture`, `Material` and `RenderTexture`.
    - `GachaMachine.BuildPile` was flagged for procedural `Mesh` leaks on each turn.
    - `TcgPackOpening.MakeGrade` was flagged for a `VolumeProfile` leak on each pack opening.
    - The inspection flagged retained delegates during rebuilds in `HsScreen`, `EyeWipe`, `HudView`, `HsUiScale.FitScreen` and `TcgBinder.Show`.
27. `HsQuality.Apply` hits a missing `m_AnyShadowsSupported` field in URP, as logged in `Player.log`. If `RenderToCubemap` fails, `HsGlassReflections.CaptureFace` leaves `AwaitingFirstCapture = true`, adding 3 s to startup.
28. `Carryable.Follow()` and `HsHairSpring.Step()` depend on FPS. `Carryable.PlaceAt` omits a `Body == null` check. `HsVrmRest.LateUpdate()` leaves matrix invertibility unchecked before `Carry()` (risking `NaN` in SpringBone) and never looks up `HsCustomerMotion` again after the first frame.
29. `PcVnPlayer.Restore` shifts the RNG sequence on `Variants` nodes, and `End()` never fires `CgUnlocked`. `TcgGame` does not save `priceySoldToday`, so reloading resets the daily expensive-singles limit.
