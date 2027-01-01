# ZeroDay settings and uninstall

## Turn a fix on or off

1. Start the game with ZeroDay installed. The mod creates its settings file the first time it runs.
2. Close the game. In the game folder, open `BepInEx/config/com.dojinshishop.zeroday.cfg` in a text editor.
3. Under `[Modules]`, find the fix you want to change. Set it to `false` to turn it off or `true` to turn it back on. To change one option within a fix, leave the main fix on and find the option in its own section below.
4. Save the file and start the game again.

| Section | Setting | Default | What it changes |
| --- | --- | --- | --- |
| `[Modules]` | `CounterGoodsLayout` | `true` | Keeps books and boxes from piling on top of each other at checkout and gives scanned items their own space. |
| `[Modules]` | `CounterTapestry` | `true` | Rolls up tapestries at the register so they take up less room. |
| `[Modules]` | `FloorPlanSafeAreas` | `true` | Fixes the gap on the upstairs landing and gives you more room to place furniture near doors and front windows. |
| `[Modules]` | `NpcRobotAi` | `true` | Helps robot vacuums move around the shop, staff reach shelves to restock them, and customers line up. |
| `[Modules]` | `ProtonPerf` | `true` | Cuts down on stutter when shelves or menus update and frees up memory used by card pictures. |
| `[Modules]` | `VisibilityUi` | `true` | Fixes disappearing items and some menu bugs, keeps card packs from vanishing if they fail to open, and keeps paid mop orders from getting lost. |
| `[Modules]` | `VisualRendering` | `true` | Softens shadows, darkens the night sky, and cuts down on frame rate drops inside the shop. |
| `[CounterGoodsLayout]` | `WidenRegisterCounter` | `true` | Makes the counter wider and moves the register screen and scanner to the side to make room for goods. |
| `[FloorPlanSafeAreas]` | `StairLanding` | `true` | Closes the gap upstairs and lets you place furniture closer to the landing. |
| `[FloorPlanSafeAreas]` | `MainDoorways` | `true` | Fixes where the game lets you place furniture around the front and street doors. |
| `[FloorPlanSafeAreas]` | `ShopFront` | `true` | Lets you place furniture closer to the shop's front windows. |
| `[ProtonPerf]` | `ShelfQuietSeconds` | `0.30` | Sets how long the game waits after a shelf change before it refreshes the shelf display. Use `0` for no wait or a value up to `1.2` seconds. |
| `[ProtonPerf]` | `CardArtIdleSeconds` | `20` | Sets how long unused card pictures stay in memory. This setting accepts `5` to `60` seconds on systems with at least 28 GiB of usable memory. |
| `[VisualRendering]` | `SmoothStockShadows` | `true` | Makes shadows around shelf stock, card racks, shop objects, and customers fade more smoothly. |
| `[VisualRendering]` | `DarkenNightSky` | `true` | Gives you a dark night sky in place of the bright white glow. |
| `[VisualRendering]` | `IndoorRenderBudget` | `true` | Shows fewer shadows from extra lights and refreshes reflections less often inside the shop to help the game run more smoothly. |

## Remove ZeroDay

1. Close the game.
2. In the game folder, delete `BepInEx/plugins/DojinshiShop.ZeroDay/` and `manifests/ZeroDay/`. If you want a fresh set of options the next time you install ZeroDay, also delete `BepInEx/config/com.dojinshishop.zeroday.cfg`.
3. If ZeroDay is the only mod you have that uses ModsBase, you can also delete `BepInEx/plugins/DojinshiShop.ModsBase/` and `manifests/ModsBase/`. Leave BepInEx and your other mods in place.

These steps remove mod files only. You can keep playing your existing saves.
