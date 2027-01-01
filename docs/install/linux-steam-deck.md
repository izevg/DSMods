# Install on Linux or Steam Deck

Steam runs the game through Proton, so it uses the Windows version of BepInEx.

1. On Steam Deck, open the power menu and choose **Switch to Desktop**. If the game is open, close it.
2. In your Steam Library, right-click Doujin Shop Simulator and choose **Manage**, then **Browse local files**. This opens the folder with `DoujinShopSimulator.exe` in it.
3. Download `BepInEx_win_x64_5.4.23.6.zip` and extract its contents into that folder. Check that `winhttp.dll` sits next to `DoujinShopSimulator.exe`. [BepInEx 5.4.23.6 release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)
4. Download `DojinshiShop-AllInOne-v*.zip`, where `*` is the release version. Extract it into the same game folder and merge the two `BepInEx` folders if asked. [Latest release](https://github.com/izevg/DSMods/releases/latest)
5. In Steam, open the game's **Properties**, select **General**, and paste this line into **Launch Options**.

   ```text
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```

6. Start the game from Steam. On Steam Deck, you can return to Gaming Mode first. To check that both mods started, open `BepInEx/LogOutput.log` in the game folder and look for `BASE_READY` and `MOD_READY`.

## Troubleshooting

- If the mod does not start, copy the launch option again. Keep the straight double quotes around `winhttp=n,b` and the space before `%command%`.
- If there is no log, reopen **Browse local files** and check that `winhttp.dll` and the `BepInEx` folder are next to `DoujinShopSimulator.exe`. If you see a folder named after either ZIP, move its contents up to the game folder.
- If the game does not start, check which Proton version Steam is using under **Properties**, then **Compatibility**. Try Proton Experimental and launch from Steam again. If you report the problem, include the Proton version you used.

[Settings and uninstall](uninstall-and-config.md)
