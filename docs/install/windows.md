# Install on Windows

1. Close the game. In your Steam Library, right-click Doujin Shop Simulator, choose **Properties**, then open **Installed Files** and click **Browse**. This opens the game folder with `DoujinShopSimulator.exe` in it.
2. Download `BepInEx_win_x64_5.4.23.6.zip` and extract its contents into the game folder. You should see `winhttp.dll` next to `DoujinShopSimulator.exe`. [BepInEx 5.4.23.6 release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)
3. Download `DojinshiShop-AllInOne-v*.zip`, where `*` is the release version. Extract it into the same game folder and let Windows merge the two `BepInEx` folders. [Latest release](https://github.com/izevg/DSMods/releases/latest)
4. Start the game from Steam.
5. Open `BepInEx/LogOutput.log` in the game folder. Look for `BASE_READY` and `MOD_READY` to check that ModsBase and ZeroDay started.

## Troubleshooting

- If **Extract All** made a folder named after the ZIP, open that folder and move everything inside it up to the game folder. The `BepInEx` folder belongs next to `DoujinShopSimulator.exe`.
- If there is no log after you start the game, check that you extracted the BepInEx ZIP and that `winhttp.dll` is next to the game file. The AllInOne ZIP contains the mods. BepInEx loads them.
- If you installed an older copy, close the game and remove the old ModsBase and ZeroDay folders and any copies of them under `BepInEx/plugins/`. Extract the new AllInOne ZIP and launch again. [Settings and uninstall](uninstall-and-config.md)

## Optional download check

To check the mod ZIP, open PowerShell in your downloads folder and compare the result with the matching line in the release's `SHA256SUMS.txt`.

```powershell
Get-FileHash -Algorithm SHA256 .\DojinshiShop-AllInOne-v*.zip
```
