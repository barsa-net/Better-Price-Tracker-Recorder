BETTER PRICE TRACKER RECORDER 2.6.0
Optional Windows recorder by Darnast

The addon works on its own. This free companion adds market snapshots
while WoW is closed or you are away from the Auction House. You choose
one market at a time. Sales are estimates and provider coverage can vary.

ABOUT THIS BUILD

This is an unofficial fork with home server support, not a release by
Darnast. It has its own installer, named after the original version plus
a revision, such as Better-Price-Tracker-Recorder-2.6.0-home.3-Setup.msi.
In Start and Windows Settings it is Better Price Tracker Recorder Home, in
%LOCALAPPDATA%\Programs\Better Price Tracker Home. Use these names where
this guide mentions the installer, app or folder. The official recorder
can stay installed. Both use the same settings and history, and only one
can run at a time. Use Start at Windows sign-in in one of them only.

QUICK START

1. Install Better Price Tracker for WoW Forever from CurseForge. Close WoW.
   If a recorder is running, choose Exit recorder in its tray menu.
2. Open Better-Price-Tracker-Recorder-2.6.0-Setup.msi and choose Install.
   The app lives in %LOCALAPPDATA%\Programs\Better Price Tracker.
   You can remove the downloaded MSI after setup. No ZIP extraction.
3. Choose whether to Start at Windows sign-in and click Continue. This
   setting is optional and off on new installs. Without it, open Better
   Price Tracker Recorder from Start each time you sign in. The same
   Start menu entry resumes setup if you close the wizard early.
4. Choose your _forever_\Interface\AddOns folder and select your region,
   realm type and faction in the market list. Click Start recording.
   Choose Done to leave the recorder running in the Windows tray.
5. Double-click the green book to check Status and coverage. After the
   first sync, launch or restart WoW. Enable Better Price Tracker and
   Better Price Tracker - Local Data. In /bpt settings choose Auto or
   Imported as the price source and leave TSM mode off.

An empty chart after setup or a priority change may mean history is still
downloading. Leave the recorder running and try /reload later. Check
/bpt status to see what WoW has loaded. Large lists can take several
hours to finish. You can use the first prices as soon as they arrive.

CHOOSING A MARKET

Use addon 2.6.0 or later for RP and RP-PvP. Select one market at a time.
Both EU and US use the same house IDs for these faction markets.
  PvP           Alliance 110    Horde 113
  Normal        Alliance 111    Horde 114
  RP            Alliance 119    Horde 120
  RP-PvP        Alliance 123    Horde 124

To switch, right-click the green book and choose Change market or AddOns
folder. Your previous archive stays in place. In /bpt settings, Automatic
matches your character's market when possible. If detection fails, click
Import market to select the same market as the recorder. Right-click to
cycle backwards. Once the new export is ready, type /reload. For example,
use /bpt market eu-120 for EU RP Horde, then /reload. Use /bpt market auto
and /reload to restore Automatic. Hardcore and neutral imports are unavailable.

Optional TSM mode uses TradeSkillMaster, its AppHelper addon and a matching
TSM Desktop App sync. It bypasses recorder prices. Untick Use TradeSkillMaster
(TSM) to return to the previous price source.

UPDATING FROM A 2.x RECORDER

1. Close WoW. Right-click the old recorder's tray icon and choose Exit
   recorder. Leave its sign-in setting alone. Run the 2.6.0 MSI. If the
   old recorder is still closing, choose Retry once it exits.
2. Review Start at Windows sign-in. When upgrading from 2.5.1, the older
   MSI may remove its startup shortcut. Tick the box again if you want
   the recorder to open automatically. Choose Update and start.
3. Check the market, sign-in shortcut and active history on the final
   screen. Click Done. Right-click the green book to check that Start
   at Windows sign-in matches your choice. Update the WoW addon separately.

Before activating, the recorder backs up your existing recorder data to
%LOCALAPPDATA%\Darnast\BetterPriceTracker-Backups. Choose Open backup
on the final screen to see it. Your markets, priority lists and history
stay in place. Keep old portable files until you verify the upgrade.

This release needs Windows and .NET Framework 4.8. It is unsigned.
If Windows blocks a download, stop and keep your protections enabled.
Do not use the withdrawn original 2.5.0 installer. See
https://recorder-for-better-price-tracker-by-darnast.vercel.app/#recovery

DAILY HISTORY

With Auto or Imported selected, press H over an item. Choose Daily
history for up to 90 completed UTC days of prices from Umbral Market.
Hover over a day to see its price and the change since the previous
day. Available base items are included regardless of your priority
choices. New items and markets can have fewer days. The recorder checks
at most once per 24 hours. Missing days stay blank. Daily prices stay
separate from hourly history, heatmaps and forecasts.

PRIORITY ITEMS

Right-click the tray icon and choose Priority items. Pick lists or type
one item ID per line under Personal IDs. For example, enter 14047 for
Runecloth. You can add a name after #. The counter allows up to 200
unique items per market. To make room, untick Alchemy.txt and select
Herbalism to keep a smaller herb list. You can also select Mining,
Tailoring, Leatherworking, Engineering, Cooking or Blacksmithing.
Choose Save priorities. Changes apply at the next scheduled checks.

Your existing Items.txt, Alchemy.txt and Enchanting.txt are preserved.
Unticking a list keeps the file and recorded history. PriorityGroups.txt
stores your choices and extra IDs. Priorities affect missed hourly prices
and detailed sales recovery. The recorder still collects hourly market
snapshots for all listed items while running.

HOME SERVER

If you run Home Ledger, an optional server for an always-on Linux machine
at home, right-click the tray icon and choose Home server. Enter its name or
IP address, click Test and then Save. This PC then collects market prices,
sales and daily history from your server, including hours recorded while
the PC was off. It looks for new data every five minutes. The server also
fills in past prices and sales of profession items, which join the hours
that this PC recorded itself. This PC still looks up its own priority items
with the providers, as described above.

When the server is off or cannot record, this PC downloads directly as
before and returns to the server by itself. Your archive stays complete on
this PC either way. Status and coverage shows which source is in use.
Leave the address blank to turn this off. Home Ledger is a separate program
and comes with its own setup instructions.

MIGRATING FROM A 1.x EU PVP HORDE RECORDER

1. Before replacing the old addon, turn off Start at Windows sign-in in
   the OLD recorder's tray menu. Exit it, wait for it to close and exit WoW.
   An old 1.x shortcut cannot be transferred automatically.
2. Keep a complete backup of the old Darnast_BetterPriceTracker folder
   outside AddOns, including Hourly.lua, .bak, BPT-History-EU113 and your
   three priority lists. Keep this backup through migration and testing.
3. Move the old addon folder out of AddOns before installing the new
   standalone addon. Keep the new recorder elsewhere. Do not merge the
   old recorder or archive into the new addon. Never run both recorders.
4. On first setup for EU PvP Horde (113), choose Yes and select the backed-up
   folder containing Hourly.lua. The recorder copies the recognized data
   and lists, validates the copies and leaves the originals untouched.
   Choose No only for a new archive. A market with a local archive already
   present will reuse it. Setup never overwrites it with another import.
5. Check the latest snapshot, priorities and imported hours before enabling
   startup in the new tray menu. Recovery cannot recreate missing backups.

HOW IT WORKS

Data by Umbral Market  https://umbralmarket.com/forever
Item links  https://umbralmarket.com/forever/item/{id}
Estimated sales  https://auctionhouse.tk.gg/data/

The recorder checks each selected market overview at most once per hour
under normal operation. The hourly price is the average of the cheapest 15% of
listed units. Estimated sales compare successive auction snapshots.
Missing observations stay unknown. A delay can reflect an upstream gap,
a requested pause, an unavailable item or a recorder that was closed.

The feeds update independently. The latest full-market data is useful
before all priority histories finish. To avoid overloading free services,
the recorder staggers recovery and remembers its request budgets across
restarts. A history query can restore several missing hours at once.

- Up to 24 missing price histories per pass, 15 to 20 seconds apart.
  Price recovery can reach back seven days. A new 195-item watchlist may
  take nine or more hourly passes to check.
- Up to 12 detailed sales histories per pass, 10 to 15 seconds apart.
  Six priority slots are checked first. The other slots rotate across
  the remaining items. Details can recover up to 30 days and may lag the
  hourly market summary by more than a day. Evidence is unavailable
  for an hour until the matching detail arrives.
- The local archive retains up to 12 calendar months of prices and
  available priority sales history. The game loads 30 days of prices.
  EU price heatmaps also use older archived weeks. US price heatmaps use
  the latest 30 days while US realm-clock handling remains unverified.

For manual edits, use Open archive and priorities in the tray menu.
Stop the recorder before editing Items.txt, Alchemy.txt or Enchanting.txt.
Personal IDs come first. An older list over the limit uses the first 200
distinct IDs. Check RecorderStatus.txt and DemandStatus.txt after restart.

PRIVACY AND STORAGE

No account, API key or character information is needed. HTTPS requests
to umbralmarket.com and auctionhouse.tk.gg identify the tool and include
your selected market and, for detailed history, item IDs. Those services
can see ordinary connection information such as your IP address. No game
credentials, chat, personal transactions, file paths or addon settings are
uploaded. The recorder does not submit orders or modify auction listings.
If you set a home server, only the address you enter receives your market
and checksums of recorded hours.

The settings, per-market archives, priorities and status reports stay in
%LOCALAPPDATA%\Darnast\BetterPriceTracker. Back up this folder while the
recorder is closed. Allow free space for up to a year of compressed history,
a separate active archive and a temporary copy during updates.

The recorder only writes a static manifest and a data table under
Interface\AddOns\Darnast_BPTData. It never edits the main addon. It uses
atomic replacement so a failed write leaves the previous import available.
If setup reports a write problem, check the selected folder and its
permissions. Keep your current backups. Do not delete a working archive
to troubleshoot a delayed data source.

UPDATING AND REMOVING

Use the latest MSI for future updates. To uninstall, turn off sign-in,
exit the recorder, close WoW and remove Better Price Tracker Recorder
in Windows Settings > Apps. Your local history and backups remain.
Remove only Darnast_BPTData from AddOns if you no longer need imports.
The main addon works on its own.

CREDITS AND LICENCE

The MIT licence covers the recorder software, build scripts, tests and
documentation. The green book icon (BetterPriceTracker.ico) is separate
Darnast artwork, all rights reserved. You may use the icon for personal
builds and redistribute it as part of an unmodified official package.
For a separately distributed fork, substitute your own icon. The code
licence gives no right to imply endorsement by Darnast.

Item references and prices use data by Umbral Market
https://umbralmarket.com/forever
Estimated sales use TK Auction House data
https://auctionhouse.tk.gg/data/
The MIT licence does not cover third-party data, artwork or game assets.
World of Warcraft belongs to Blizzard Entertainment. This project is
independent of Blizzard, CurseForge, Overwolf and the data providers.

MIT License

Copyright (c) 2026 Darnast

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
