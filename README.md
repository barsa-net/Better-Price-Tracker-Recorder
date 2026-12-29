# Better Price Tracker Recorder

**Auction history for WoW Forever, even when the game is closed.** This optional Windows tray app by **Darnast** saves price snapshots on your PC. The [Better Price Tracker addon](https://www.curseforge.com/wow/addons/better-price-tracker) reads them when you log in or reload the UI.

[**Download and setup**](https://recorder-for-better-price-tracker-by-darnast.vercel.app/) · [Verify the installer](#verify-the-installer) · [Build from source](#build-from-source) · [Contribute](CONTRIBUTING.md)

## For players

1. Install the addon from CurseForge and close WoW. Get the MSI from the [recorder website](https://recorder-for-better-price-tracker-by-darnast.vercel.app/). Check the download before opening it.
2. Choose your AddOns folder and one market. The recorder supports Alliance and Horde in EU and US on PvP, Normal, RP and RP-PvP. Starting at Windows sign-in is optional.
3. Double-click the green book in the tray. Once **Latest full snapshot** has a time, start WoW and enable **Better Price Tracker** and **Better Price Tracker – Local Data**. Choose Auto or Imported in `/bpt settings` and leave TSM mode off.
4. Hover over an item and press **H** for its history. If a chart is empty, let the recorder finish syncing and try `/reload` later. Check `/bpt status` to see what the game loaded.

The recorder can recover up to seven days of hourly prices for priority items and up to 90 completed days of daily history, subject to provider coverage. Sales figures are estimates. See the [player guide](companion/BetterPriceTracker/README.txt) for updates, market switching, storage and removal.

## This fork: record while your PC is off

This unofficial fork can use an optional home server, Home Ledger. That is a separate program for a small Linux container, such as on Proxmox. Your PC collects prices, sales and daily history from it, and downloads directly whenever the server is unavailable.

The fork has its own version numbers and installs next to the official recorder. [About this fork](FORK.md) covers that and updates from the original. The sections on verifying the installer and comparing the 2.6.0 executable apply to the official download only.

## What runs on your PC

| Activity | What to inspect |
| --- | --- |
| Market requests | [Recorder.cs](companion/BetterPriceTracker/Recorder.cs), [Daily.cs](companion/BetterPriceTracker/Daily.cs) and [Demand.cs](companion/BetterPriceTracker/Demand.cs) contact [Umbral Market](https://umbralmarket.com/forever) and [TK Auction House](https://auctionhouse.tk.gg/data/) over HTTPS. The providers see your IP, requested market and relevant item IDs. |
| Home server | [HomeServer.cs](companion/BetterPriceTracker/HomeServer.cs) is off until you enter an address. It then sends your market and hashes of recorded hours to that address only. |
| Storage | [Setup.cs](companion/BetterPriceTracker/Setup.cs) and [FirstRun.cs](companion/BetterPriceTracker/FirstRun.cs) handle settings, backups and optional sign-in. Archives live under `%LOCALAPPDATA%\Darnast\BetterPriceTracker`. |
| Game import | [Export.cs](companion/BetterPriceTracker/Export.cs) and [Seasons.cs](companion/BetterPriceTracker/Seasons.cs) prepare local data. The dedicated `Darnast_BPTData` folder contains the import. The recorder does not place orders or need game credentials. |
| Installation | [recorder_msi.py](tools/recorder_msi.py) defines the Windows Installer package, Start menu shortcut and interactive setup. |

## Verify the installer

**Version 2.6.0** is the first public source snapshot. The existing unsigned MSI was built before this repository's automated release workflow. Keep Windows protections enabled. If Windows blocks the download, stop.

Run PowerShell from the folder containing the original installer.

```powershell
Get-FileHash .\Better-Price-Tracker-Recorder-2.6.0-Setup.msi -Algorithm SHA256
```

Expected SHA-256 for the 348,160-byte MSI

```text
6a88a42bce7c50bb63f60480cf13a8c30bf2e5b0d372b4b9ecadd507232214d3
```

A match confirms the bytes match this release. It cannot establish safety. The original MSI has no GitHub build attestation. The [Windows workflow](.github/workflows/windows.yml) is set up to publish checksums and build attestations for future versioned installers. For those releases, use the GitHub CLI and the downloaded file name.

```powershell
gh attestation verify .\Better-Price-Tracker-Recorder-X.Y.Z-Setup.msi --repo darnast-dev/Better-Price-Tracker-Recorder
```

## Build from source

Use 64-bit Windows with .NET Framework 4.8 and **64-bit CPython 3.12**. The installer uses the standard library's `msilib` module. No additional Python packages are required. From the repository root, with `python` resolving to that interpreter, run

```powershell
python tools/build_recorder.py --build
python tests/inspect_msi.py
```

The build runs offline tests and writes `dist/BPTRecorder.exe` and an MSI to `dist`. The second command checks the installer database and compares the embedded files without installing the app.

### Compare the original 2.6.0 executable

After building, run this check with the original download.

```powershell
python tests/compare_260.py "$HOME\Downloads\Better-Price-Tracker-Recorder-2.6.0-Setup.msi"
```

The check first verifies the original MSI and its embedded executable by SHA-256. It then compares the executable with your build, ignoring only the PE timestamp and the compiler-generated module ID in its binary and text forms. The compiler version can affect the result. The comparison covers the executable only. Locally rebuilt MSI files have fresh package metadata and include the licence in the installed guide.

## Licence and credits

The recorder code, build scripts, tests and documentation are [MIT licensed](LICENSE). See [NOTICE](NOTICE) for the icon, brand and third-party data. The in-game addon is distributed separately.

Data by [Umbral Market](https://umbralmarket.com/forever) · Estimated sales from [TK Auction House](https://auctionhouse.tk.gg/data/)
