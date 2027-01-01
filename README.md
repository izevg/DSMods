# DojinshiShop Mods

ZeroDay gives Doujin Shop Simulator a roomier checkout and a darker night sky, smooths shadows, and fixes bugs with furniture placement, card packs, and mop deliveries. It cuts indoor stutter and helps staff and robot vacuums get around, and the pack includes ModsBase, the shared library our mods use.

## Quick install

1. In Steam, open the game's **Properties**, choose **Installed Files**, then click **Browse**. Download `BepInEx_win_x64_5.4.23.6.zip` and extract its contents into that folder, next to `DoujinShopSimulator.exe`. BepInEx lets the game load mods. [BepInEx 5.4.23.6 release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)
2. Open the latest release and download `DojinshiShop-AllInOne-v*.zip`. The `*` stands for the release version. Extract it into the same game folder. If you prefer separate downloads, extract `DojinshiShop-ModsBase-v*.zip` first and `DojinshiShop-ZeroDay-v*.zip` second. [Latest release](https://github.com/izevg/DSMods/releases/latest)
3. Launch the game from Steam. On Linux or Steam Deck, first open the game's **Properties**, select **General**, and paste `WINEDLLOVERRIDES="winhttp=n,b" %command%` into **Launch Options**.

[Windows](docs/install/windows.md) · [Linux and Steam Deck](docs/install/linux-steam-deck.md) · [Using with CustomItems](docs/install/customitems.md) · [Settings and uninstall](docs/install/uninstall-and-config.md)

## What ZeroDay fixes

- Checkout has a wider counter and separate space for scanned goods, so books are less likely to end up hidden under boxes. Tapestries roll up at the register to leave more room.
- Shadows fade more smoothly around shelves and card racks. The sky gets dark at night instead of glowing white.
- Shelves and menus cause less stutter when they update. Inside the shop, fewer shadows and less frequent reflection updates help keep the frame rate steady.
- Robot vacuums take better routes around the shop, staff have an easier time reaching shelves to restock them, and customers line up more reliably.
- The gap on the upstairs landing closes, and you can place furniture closer to stairs, doors, and the front windows.
- You keep your card pack or promo credit if a pack fails to open. If you already paid for a spare mop, the game holds the order until your current mop is gone.

You can turn each group of fixes off in the settings file. [How to change ZeroDay's settings](docs/install/uninstall-and-config.md#turn-a-fix-on-or-off)

## Quick troubleshooting

- **The mod didn't load.** Check that `winhttp.dll` sits next to `DoujinShopSimulator.exe`. If you're on Linux or Steam Deck, check the Steam launch option in step 3 and start the game through Steam.
- **The ZIP made an extra folder.** Open the folder named after the ZIP and move its contents up to the game folder. Let the `BepInEx` folders merge.
- **You only installed ZeroDay.** Add ModsBase from its own ZIP, or use the AllInOne ZIP for both mods.
- **You want to turn off a fix.** Close the game, change that fix to `false` in `BepInEx/config/com.dojinshishop.zeroday.cfg`, then save and relaunch. [Find the setting you need](docs/install/uninstall-and-config.md#turn-a-fix-on-or-off)
- **You're updating the pack.** Close the game and remove the old ZeroDay and ModsBase folders from `BepInEx/plugins/`, including any copies you kept there. Extract the new AllInOne ZIP into the game folder.

## For developers

To verify the release downloads, compare their SHA-256 hashes with `SHA256SUMS.txt`. The Windows guide has a PowerShell example. [Download check](docs/install/windows.md#optional-download-check)

[Changelog](CHANGELOG.md) · [Platform](docs/architecture/platform.md) · [SDK](docs/architecture/sdk.md) · [Testing](docs/architecture/testing.md) · [Game research](docs/research/README.md)
