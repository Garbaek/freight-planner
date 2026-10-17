# Changelog

## 0.9.3 — 2026-10-17

Windows and Android.

- **Contracts bigger than your hold are planned as several trips.** Check a hauling job with more cargo than the ship takes (66 SCU in a 24 SCU Nomad) and Plan checked jobs splits it into full trips that fit the cargo grid (24 + 24 + 18 SCU) on one route, instead of refusing it with "exceeding the ship capacity". The plan, the route window, the tablet steps and Execute route say which trip each pickup and drop-off belongs to. A suggested run still fits in one hold-full and says how many trips a larger contract needs. Only cargo whose crates never fit the grid is still refused.
- Execute route has rows for each trip. The game log ticks every trip of a leg once that leg is fully delivered; the trips before that are ticked by hand.
- A Star Citizen referral code is shown next to the account buttons on Windows and on the tablet's sign-in screen. Clicking it copies the code and opens the RSI enlist page.
- Trade ideas no longer crash when a UEX upload finishes after the window was closed.

## 0.9.2 — 2026-10-16

Windows app only; the Android app stays at 0.9.1.

- **Read Game Log** under Settings > Account, for signed-in accounts, off by default. Freight Planner follows the game's own `Game.log`: accepting and delivering hauling contracts ticks **Execute route**, and commodity kiosk buys and sells are recorded in the running trade run and the trading journal with the exact SCU and price, including buys made in several goes.
- Safe across game crashes: the login replay of active contracts resumes them by mission ID instead of adding them again, delivery progress never moves back, ticks are only ever added and one you remove is not put back, and where the ship is never ticks anything. Each trade is kept once, however often the log is read.
- **Execute route** runs itself: ticking **Load** means all of that cargo is loaded (no SCU to type), the current stop moves on when its rows are ticked, and leg times are learned from one finished stop to the next. With the game log, the cargo pickup ticks Collect and Load, and an accepted contract no longer drops out of the plan when its offer timer runs out.
- **Execute route** starts with an **Accept contracts** window: tick each contract you have accepted in the game before you fly (the ones the game log has seen are ticked already). Each drop-off now has an **Unload** row before **Deliver**, as each pickup has Collect and Load; the game log ticks both when a delivery completes.
- New **Game log** window: the contracts being followed with their outcome and reward, the kiosk trades and what became of them, and contracts not seen since a restart, to mark as still active or lost.
- **Completed contracts on the website.** With community statistics on and the game log read, each hauling contract the game reports complete is sent once, with its mission ID, SCU, reward and times, to the new **Completed contracts** totals and top-10 below the community trade tracker. Opting out hides them again, as it does trade runs. Needs the updated server.

## 0.9.1 — 2026-10-15

Android app only; the Windows app stays at 0.9.0.

- **Display themes** on the tablet, which 0.9.0 left out by mistake. Besides the standard Logistics Terminal there are Industrial Hauler, Luxury Trader and Smuggler; choose one with **Display theme** on the sign-in screen or **Theme** in the cockpit. They are supporter themes, free while testing. Installs over 0.9.0 and stays signed in.

## 0.9.0 — 2026-10-15

- New **Sell cargo** tab in the trading window for cargo you already carry, such as a mission reward: pick where you are, how many SCU and which commodity, and it lists every terminal that buys it with the price, what your load brings (limited by reported demand), the distance and the difference against selling where you are. Uses UEX prices and your own confirmed ones, like Trade ideas.
- Trade ideas now separate the reported maximum from a conservative **Likely SCU** and **Expected profit**. The estimate uses UEX user-trade averages plus the pilot's own actual purchase fills and buyer acceptance from earlier runs.
- Starting a run uses the likely load and its valid crate breakdown by default; untick **Start with likely SCU** to deliberately try the reported maximum.
- Routes have a Low / Medium / High / Unknown risk explanation using UEX sample counts, price volatility and route score. Hover the risk cell to see the evidence instead of trusting a single opaque ranking.
- Trade ideas rank by expected profit by default; **Maximum profit** remains available for comparing the theoretical upside.
- Windows and Android now ask for the actual SCU and unit price at purchase instead of silently treating the route estimate as fact. The plan and the real cargo lot are kept separately.
- **Record sale** can be used repeatedly: a terminal may buy only part of the cargo, the remaining SCU stays visible, and the next transaction can use the planned buyer or another UEX-priced buyer. The run completes only when all bought SCU are accounted for.
- Optional personal UEX trade-history sync adds the actual purchase and every actual sale transaction separately, retaining each returned UEX ID so retries do not duplicate a transaction.
- The trading journal stores sale legs, shows partial cargo lots and calculates completed revenue from the exact transactions. Existing completed rows migrate to a single sale leg automatically.
- A separate opt-in community tracker sends completed runs to the Docker-hosted account server. The website shows total sales volume, SCU, completed runs, participating pilots and a top-ten leaderboard; retries are idempotent and opting out hides earlier contributions from public totals.
- The website now has ALTCHA-protected account creation followed by email verification. Windows and Android open that page for new accounts, while sign-in remains in the apps.
- Both apps have an off-by-default anonymous launch counter. The server keeps daily platform/version totals only, with no installation or account identifier and no per-launch event rows.
- An unfinished commodity run now survives a Windows restart with its real purchase, partial sales and checkpoint times. Startup reconciles the saved run with the newer SQLite journal when necessary, retains UEX transaction IDs, reopens the Windows monitor and safely republishes after the tablet is linked again.
- Active-session writes are atomic, and **Clear batch** now clears hauling contracts without discarding the separate commodity run.
- Windows now stays signed in with a rotating refresh token protected by Windows Credential Manager. Sign-out removes the local credential even when the server is unavailable and attempts to revoke it remotely.
- A still-valid tablet pairing reconnects automatically after a Windows restart. Its receiver token and last processed command ID are protected with the account session, preventing an old queued purchase or sale from being replayed after recovery.

## 0.8.2 — 2026-10-11

Windows app only; the Android app stays at 0.8.0. If you sent reports to UEX with 0.8.0, check them: see the first and the last point.

### Market reporter

- **Sell prices are no longer reported as buy prices.** On a terminal seen from the side, the lit shop tab was looked for in the wrong place, so prices from LOCAL MARKET VALUE could land under Buy (and went to UEX that way, where they were declined). The same fault made crate sizes and the re-reading of prices miss on such screenshots. All three now look at the right spot.
- The side of a price is never guessed. It comes from the lit tab and from the headings in the list; when those disagree or cannot be read, the price goes in neither column and you type it where it belongs. Before, such a price started under Buy.
- A price moved to the column the screenshot contradicts is refused, and a price on a side UEX does not have for that terminal gets a remark before you send it. That is the check UEX itself reports as `price_swapped`.
- A price that lost its first digit (`,800` for 5,800) is no longer taken as a price, and prices whose unit was misread (`/5CU`) are read.
- Crate sizes follow a sloping row of boxes instead of cutting off its first box, which gave `2,4,8,16,24,32` for a full row. Where the boxes cannot be told apart the sizes are left empty.
- **Prices from your own cargo stay on your PC.** The left side of the terminal shows what you would be paid for what you carry, which is not always the price the terminal lists (39,258 against 39,000 for the same commodity on one visit), and shows nothing of the terminal's stock. Such a row's stock, status and crate cells are now shut, so the amount you carry cannot be typed in as the terminal's stock and sent to UEX. Report sell prices from the LOCAL MARKET VALUE tab.

### Good to know

- Nothing changed in `market.db` or in the settings: extract the ZIP into a new folder and copy your files across as before, `market.db` included.

## 0.8.0 — 2026-10-10

Everything since 0.6.0; there was no public 0.7.

### Trading (new)

- **Trade ideas.** Pick the station you are at and get what your ship can buy there and where to sell it, best profit first, with the outlay, the crates to ask for, and the source, age and confidence of each price. Illegal goods are marked.
- **Market reporter.** Reads a commodity-terminal screenshot: buy and sell prices, shop quantity, stock status and crate sizes, shown next to UEX's price. Each figure is read four times and counts when most readings agree. Every cell can be edited, and a row is used only once you have ticked it as checked.
- **Your own prices** are kept in `market.db` and can be used together with UEX's, instead of them, or not at all.
- **Submit to UEX** (optional, for UEX data runners). Shows exactly what will be sent and waits for your approval; nothing is sent on its own. Rows that break UEX's Data Runner guide are left out and named. The app token and secret key are stored in Windows Credential Manager.
- **Trading journal.** The runs you actually flew, with gross and net profit, return and profit per hour.
- **Market history.** Every saved observation, with the change against the one before it.

### Tablet

- **Trade runs on the tablet.** Send to tablet on the Trade ideas tab. The tablet shows what to buy and where to sell it, and a box for each step: purchased with auto loading or loaded manually, undocked, quantum travel done, jumped to the other system when the run crosses one, docked, unloaded, sold. It shows the time of each tick and how long the step took, the time spent, and aUEC per hour and per minute. The ticks go back to the PC and complete a row in the trading journal.
- A plan reaches the tablet only when you press **Send to tablet**, not while you are still choosing contracts.

### Planner

- A ship in `ships.json` can list its cargo grids. Crates then have to fit on the grid, so a 24 SCU job in 8 SCU crates is no longer offered for the Nomad. A load for a ship without grids is marked theoretical.
- Consolidated Outland Nomad added, with its grid.
- A commodity-terminal screenshot is no longer read as a contract.

### Android app 0.8.0

- Trade-run screen with the clock. Needs the Windows app 0.8.0 to send a run. Installs over 0.6.0 and stays signed in.

### Good to know

- The account server's protocol is unchanged, so 0.6.0 and 0.8.0 apps can be mixed. An older tablet app shows a trade run as a plain checklist without the clock.
- New local file: `market.db`. To update, extract the ZIP into a new folder and copy `settings.json`, `travel-times.json`, `ignored-images.json`, `active-session.json` and `plan-history/` across from the old one.
- The repository now has tests: `dotnet test tests\FreightPlanner.Tests`.

## 0.6.0 — 2026-10-04

First public alpha: the Windows planner, which turns hauling-contract screenshots into one packed route, and the Android checklist app.
