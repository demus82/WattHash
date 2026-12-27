# <img src="src/WattHash/Resources/logo.png" alt="" width="48" align="absmiddle"> WattHash

Runs a console program only while [Nord Pool](https://www.nordpoolgroup.com/en/) electricity is cheap. It works with pretty much any `program.exe --flags` you would start in a console window: a crypto miner, a distributed computing client, a long calculation that saves its progress.

**Currently optimized and tested only for Finland:** the Finnish price zone, VAT and electricity tax.

WattHash is a small Windows app. You give it a program, its flags (command-line arguments) and a price limit. It follows the Finnish 15-minute spot price, starts the program when a long enough cheap spell is ahead (an hour by default) and stops it when the price rises.

It was made for crypto mining and has been tested with miners, so it also looks after the GPU. While it waits, an NVIDIA card is released from whatever the program left behind and idles as usual. When you press Stop or exit, WattHash restores the GPU settings you had before you pressed Start.

The app and the rest of this page say *miner* for the program you schedule, whatever it is. See [Which programs work](#which-programs-work).

## What it does

- Starts and stops any `program.exe --flags` style console program by the total electricity price (spot + VAT + electricity tax + transfer fee + your retailer's margin).
- Keeps several profiles, each with its own program and flags. If an update moves the program, it warns you and lets you browse for the new one without touching the flags.
- Restarts a crashed miner, or one that couldn't be launched, after 10 seconds. After 3 failures within 10 minutes it gives up and waits for you.
- Never touches the GPU until you press Start. After Start, whenever the miner stops, the GPU is released from what the miner left behind (clock locks, power limit, core offset) and idles as usual. Stop and Exit restore your settings, optionally by re-applying an MSI Afterburner profile, and you can have that profile re-applied at every pause too.
- Fetches prices from free public sources, with fallbacks. No accounts or API keys.
- Shows the current price, the next 15 minutes, the next hour's average, the next cheap window and the session's runtime and downtime.
- Uses almost no CPU and no GPU while it waits. It never keeps the PC awake and never starts with Windows: you launch it, and nothing mines until you press Start.

## Which programs work

Any Windows `.exe` that runs in a console window and takes its settings as arguments. A few things to know if yours isn't a miner:

- **It should run until it is stopped.** WattHash can't tell "finished" from "crashed": a program that ends by itself while electricity is cheap is started again after 10 seconds, and after 3 exits within 10 minutes WattHash gives up. A job that ends should be one you can safely run again.
- **It should cope with being stopped at any time.** WattHash sends Ctrl+C and gives the program time to finish (the **Stop timeout** in **Settings → General**), then terminates it. A program without a console can't receive Ctrl+C and is terminated at once. The next cheap spell starts it from the beginning with the same flags, so it has to save its own progress.
- **Its file name should be its own.** WattHash takes any running program with the same file name for another copy of yours, and won't start next to it. With a shared one such as `python.exe`, it offers to stop *every* running `python.exe`.
- **It runs as administrator**, like WattHash itself.
- **The GPU steps still run.** If you have an NVIDIA card, WattHash resets its clock locks and puts back the power limit and core offset around every start and stop, even if your program doesn't use the GPU. See [GPU release and restore](#gpu-release-and-restore).

## Requirements

- Windows 11, x64.
- Administrator rights. WattHash asks for them (UAC) every time it starts, because miners need them to apply their overclocks, and the program it starts inherits them.
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64), installed once for the whole PC. If it's missing, `WattHash.exe` says so and offers **Download it now**, which opens the right installer download.
- For the GPU release and restore: an NVIDIA GPU and driver. Without one, WattHash still schedules your program and runs your restore command, but it can't undo what a crashed miner leaves on the card.

## Install and uninstall

Unzip it to a folder of its own and run `WattHash.exe`. Everything WattHash saves stays in that folder (see [Files](#files)): no registry, no AppData, no scheduled tasks. To uninstall, exit WattHash and delete the folder.

**Pick a folder only administrators can change**, such as `C:\Program Files\WattHash`. WattHash runs as administrator and starts the miner and the restore command named in `data\settings.json`. In a folder you can write to without UAC, such as Downloads or Desktop, any program running as you could edit that file and have its own program started with administrator rights the next time WattHash starts the miner or restores the GPU, which it also does on its own. The same goes for the miner's folder: WattHash runs whatever program is at that path.

## Quick start

1. Run `WattHash.exe` and approve the UAC prompt.
2. If MSI Afterburner is installed, WattHash asks once whether to re-apply its Profile 1 when you press Stop or exit. Say Yes if Profile 1 holds your everyday GPU settings.
3. Open **Settings → Profiles → Add**. Pick the program with **Browse…** and paste only its flags, for example for a miner:

   ```
   --algorithm randomx --pool pool.example.com:3333 --wallet YOUR_WALLET_ADDRESS
   ```

   If you paste a whole line from a `.bat` file, WattHash warns that the flags start with a program name. **Remove it** takes the program off; nothing changes until you click it. It also warns when the flags span more than one line, for example the miner line plus `pause`: the miner gets one command line, so a line break would end up inside the last flag. **Join into one line** puts them on one line, and you delete anything that isn't a flag.
4. In **Settings → General**, set the **price threshold**: the highest total price, in c/kWh, at which the program may run. Add your transfer fee and your retailer's margin from your bill if you want them counted.
5. Press **Start**.

Closing the window with X hides it to the tray. Use **Exit** (button or tray menu) to quit.

| Button | What happens |
|---|---|
| Start | Automatic mode. The miner runs whenever the run rule allows; otherwise the GPU is released at once. After the miner has failed, Start tries again. |
| Stop | Stops the miner cleanly and restores your GPU settings (if WattHash changed them). |
| Override | Starts the miner now, whatever the price. It runs until you press Start or Stop. |
| Exit | Like Stop, then quits. If WattHash never changed the GPU, it leaves the GPU and Afterburner alone. |

## How the price is calculated

```
total (c/kWh) = spot × (1 + VAT) + electricity tax × (1 + VAT) + transfer fee + margin
```

A negative spot price is used as is, without VAT.

| Setting | Default | Entered as |
|---|---|---|
| VAT | 25.5 % | % |
| Electricity tax, class I | 2.325 c/kWh ex VAT (2.24 energy tax + 0.085 security-of-supply fee, from 1 April 2026), shown as 2.918 c/kWh with VAT | c/kWh ex VAT, with "Reset to default" |
| Transfer fee (the usage part of sähkönsiirto) | 0 | c/kWh **including VAT**, as on your bill |
| Retailer margin (marginaali) | 0 | c/kWh **including VAT**, as on your bill |
| Threshold | not set | total c/kWh |

- Every cost field is optional: an empty field counts as 0. With all of them empty, the threshold is compared with the bare spot price.
- VAT is added only to the spot price and the electricity tax. The transfer fee and margin already include it.
- Monthly fixed fees are not counted, because they don't depend on usage.
- Settings shows how the current slot's total is made up, so you can check it against your bill.

**Transfer fee types:**

| Type | Rate |
|---|---|
| Flat (default) | The same fee at every hour. |
| Day / night (aikasiirto) | Day fee from 07:00 to 22:00 every day, night fee at other times. The hours can be changed. |
| Seasonal (kausisiirto) | Winter-weekday fee from 1 November to 31 March, Monday to Saturday, 07:00–22:00; the other fee at all other times. Public holidays are not treated specially. |

Each type keeps its own values, so switching types loses nothing.

## Price sources

WattHash tries these in order and uses the first valid answer that has a price for the current 15 minutes. An answer without it, from a source that has stopped updating, doesn't stop the next sources from being asked:

| # | Source | VAT in its price | How WattHash uses it |
|---|---|---|---|
| 1 | [porssisahko.net](https://porssisahko.net) | included (25.5 %) | divides by 1.255, a fixed constant of this source |
| 2 | [spot-hinta.fi](https://spot-hinta.fi) | both offered | uses the price without tax |
| 3 | [Elering](https://dashboard.elering.ee) (Estonian grid operator) | excluded | uses it as is (converted from €/MWh) |

- Every price is stored without VAT, and VAT is added in exactly one place, so it is never added twice.
- **When:** at launch if the rest of today is missing, and every day at 15:00 Finnish time plus a random 0–5 minutes (so that users don't all hit the free services at once). If tomorrow's prices are not out yet, it retries every 15 minutes.
- **Cross-check:** after the daily fetch WattHash asks the next source too and compares. If they differ by more than 0.05 c/kWh it shows "Price sources disagree — check the VAT setting". This catches a source that changes how it reports VAT.
- If every source fails, WattHash keeps using its cache and retries every 15 minutes. Without a price the miner doesn't start, and a running miner stops.
- Prices are cached for 3 days in `data/prices.json`, so a restart works offline. Apart from these requests WattHash makes no network calls.

## Run rule

Prices come in 15-minute slots. In automatic mode:

- **Start:** every slot in the next *minimum cheap run* has a price, and each is at or under the threshold. The minimum cheap run is set in **Settings → General**: 15–240 minutes in 15-minute steps, 60 by default. So with the default the miner only starts when a full cheap hour is ahead, and every automatic run lasts at least that long. With 15 it starts whenever the current slot is cheap.
- **Stop:** the current slot's total is over the threshold, or it has no price.
- The rule is checked at every slot boundary (:00, :15, :30, :45), and when you press Start, when new prices arrive, when you change settings or the profile, and when the PC wakes from sleep.
- **Crashes:** if the miner exits on its own while it should keep running, WattHash restarts it after 10 seconds. After 3 unexpected exits within 10 minutes it stops trying, releases the GPU and shows **Failed** until you press Start, Override or Stop.
- **Another miner:** if a program with the same file name as one of your profiles is already running, WattHash asks before it stops it. It never starts a second miner next to it.

## GPU release and restore

**Before Start**, WattHash only reads the GPU. At launch it saves a snapshot of each NVIDIA GPU's power limit and core clock offset in `data/gpu-snapshot.json`.

**The release** (automatic mode, once each time the miner stops), through the NVIDIA driver's NVML interface:

- the clock locks are released;
- the power limit and the core clock offset go back to the snapshot (the memory offset is never written).

That undoes the power limit, clock lock and core offset a miner killed mid-run leaves behind, and the driver then idles the card on its own (with one exception, under **Known limits**). Nothing is locked, so a video or a game while WattHash waits runs at normal clocks.

**Also run when mining pauses** (**Settings → GPU restore**, off by default): after the release, WattHash also runs your restore command, so the PC is back on your everyday settings, such as your Afterburner profile, if you use it during a pause. It runs once per pause, and only when the restore command is on.

**Before the miner starts**, the same steps run without the wait. The miner then applies its own settings from its flags.

**Stop and Exit** run the full restore: release the clock locks, put the power limit and core offset back to the snapshot, then run the restore command if you set one (**Settings → GPU restore**). With MSI Afterburner the command is `MSIAfterburner.exe -m -Profile1`. `-m` keeps Afterburner minimised, and the slot drop-down picks Profile 1–5. WattHash never edits Afterburner's own files.

**Known limits:**

- **An idle card can stay at full memory clock.** On some PCs another app in front (seen with an Electron desktop app and two displays attached) keeps an idle NVIDIA card in P0 with the memory at full speed, about twice the idle draw. WattHash can't prevent that, and clock locks don't end it. Switching to another window does.
- **A killed miner can leave the idle card in P5.** A miner that is killed or crashes skips its own clean-up on exit. On the PC WattHash was tested on, the idle card then reported the P5 power state instead of P8, at the same idle clocks and power. Neither WattHash's restore nor an Afterburner profile ended it; the miner's next clean exit did. Whether it holds the memory clock down under load wasn't tested.
- **Offsets set outside NVML are invisible to WattHash.** That includes Afterburner's curve and offsets, and anything a miner sets through other interfaces. If a miner is killed uncleanly and leaves such settings behind, only the restore command (for example Afterburner's profile) can put them back.
- Only NVIDIA GPUs are managed. The miner's window may open normally even if you choose Minimised or Hidden, when Windows Terminal is the default console host.

## Files

All in the folder that contains `WattHash.exe`:

```
WattHash.exe
data/settings.json         settings and miner profiles (contains your wallet and flags: don't share it)
data/prices.json           price cache, last 3 days
data/gpu-snapshot.json     GPU values from before Start, and the restore-pending marker
logs/watthash-YYYY-MM-DD.log   daily log, kept 14 days
```

## Reporting a problem

Open [Issues](https://github.com/demus82/WattHash/issues) on GitHub. **Settings → About** shows WattHash's version, links to this page and opens the app folder, where `logs/` holds the logs. Add the version and the log lines around the problem. WattHash doesn't write your miner's flags into its log, but read the lines before you post them.

For anything else, write to [watthash.salute816@passinbox.com](mailto:watthash.salute816@passinbox.com). The link in **Settings → About** starts an e-mail with WattHash's version already in the subject.

## Building from source

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
dotnet build WattHash.slnx
./build/publish.ps1
```

`publish.ps1` writes `WattHash-<version>-win-x64.zip` (needs the .NET 10 Desktop Runtime) into `artifacts/`. It doesn't unpack anything to `%TEMP%` at run time.

## How to support

The best way to support WattHash is to use it, test it, tell others about it and contribute to it with code or [bug reports](https://github.com/demus82/WattHash/issues).

If you want to support the project in some other way, please contact me: [watthash.salute816@passinbox.com](mailto:watthash.salute816@passinbox.com).

## Disclaimer

- **Use at your own risk.** Mining loads your hardware heavily, and miners apply their own overclocks and undervolts from their flags. WattHash itself only releases the clock locks and puts back the power limit and core offset it saved before Start; it can't see or undo every setting a miner or another tool makes.
- **Price data comes from third-party services** that WattHash doesn't control and that may be late, wrong or unavailable. Check the breakdown in Settings against your own electricity contract.
- WattHash is not affiliated with NVIDIA, MSI, Nord Pool or any of the price sources.
- There is no warranty of any kind; see the licence.

## Licence

[MIT](LICENSE)
