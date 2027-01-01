# Using ZeroDay with CustomItems

ZeroDay works alongside CustomItems. We tested both mods together in the game under Proton with CustomItems v1.14.1 on game build 27641592.

## Install them together

1. Install BepInEx and `DojinshiShop-AllInOne-v0.1.0.zip` using the guide for your system. [Windows](windows.md) · [Linux and Steam Deck](linux-steam-deck.md)
2. Install CustomItems as usual. Unzip its download into the game folder next to `DoujinShopSimulator.exe`. [Rantark's CustomItems v1.14.1 release](https://github.com/Rantark/doujin-shop-custom-items/releases/tag/v1.14.1)
3. Check that each mod has its own folder directly inside `BepInEx/plugins/`, then start the game from Steam.

   ```text
   BepInEx/plugins/
     DojinshiShop.ModsBase/
     DojinshiShop.ZeroDay/
     CustomItems/
   ```

When ZeroDay runs into a custom item format it can't handle, it lets CustomItems handle that item. Your custom items can still go on shelves and through checkout.

## Report a problem

Include these details so we can try the same thing in-game.

- Your game version or Steam build number.
- Your operating system and, if you use Proton, its version.
- Your BepInEx, ModsBase, ZeroDay, and CustomItems versions.
- The name of the item that caused trouble.
- The steps to see the bug and what happened in the game.
- The lines around the problem from `BepInEx/LogOutput.log`.

[CustomItems compatibility tests for developers](../architecture/testing.md)
