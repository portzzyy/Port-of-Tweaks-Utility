# Port of Tweaks Util

A PC health check and tuning tool for gamers that measures before it recommends anything. Scans change nothing; tweaks are recorded first, checked after, and can always be undone.

## For users

**Requirements:** Windows 10 22H2 or Windows 11. No installation, no admin rights, no .NET needed, no internet connection used.

1. Download `PortOfTweaksUtil.exe`. Use the **x64** build for almost all PCs, or the **ARM64** build for Snapdragon/ARM laptops.
2. Double-click it.
3. Windows may show "Windows protected your PC", because this early build isn't code-signed yet. Click **More info → Run anyway** only if you got the file from a source you trust.
4. The app scans automatically (5–30 seconds) and shows:
   - **Dashboard** — overall status, the health check (every finding, most serious first, with what to do), and a summary of your PC.
   - **Hardware** — CPU, GPU, memory modules, drives, displays, network adapters.
   - **Background apps / Startup apps** — overlays, RGB tools and startup entries.
   - **Tweaks** — changes that apply to your PC, each with a switch (see below).
   - **Changes** — everything the app has changed, with Undo.
   - **Report** — save everything as HTML, Markdown or JSON.

If it finds crashes, hardware errors or a failing drive, it says **"Fix stability before tuning"** first.

### Tweaks and undo

The **Tweaks** page only lists changes that apply to your PC, each with its evidence, risk, and how to check it yourself. Flip a switch and a live panel shows every step:

1. checks the tweak applies to your PC
2. reads your current value
3. saves it to the change log (`%LOCALAPPDATA%\Port of Tweaks Util\changes.jsonl`) **before** changing anything
4. makes the change
5. reads it back to confirm it took effect — if not, puts your original back automatically

The **Changes** page lists everything the app has changed, with **Undo** for each and **Undo all**. If the app is closed mid-change, it offers to put your original values back next time it opens. Tweaks that need administrator rights ask for permission once, for that one change; the app itself never runs as admin.

The page has **PC** and **Laptop** sections; it opens on the one that matches your machine, and the other is shown for reference only.

Every tweak passed a placebo check (research into whether it measurably does something) before it was added:

- **Recommended** when your PC needs it: mouse acceleration off, pointer speed 1:1, monitor at its highest refresh rate, Balanced power plan for AMD dual-CCD CPUs, Game Mode on.
- **Optional** (before/after test, never pushed): hardware GPU scheduling, Energy-Efficient Ethernet off, disabling startup apps (Task Manager-style, nothing deleted), clearing shader caches.
- **Guides** for things the app never changes itself, filtered by the risk level you choose: frame caps/VRR/Reflex, USB and polling rate, overlays, drivers (risk 0); XMP/EXPO, Resizable BAR, RAM slots, fan curves, clearing CMOS (risk 1, BIOS); PBO/Curve Optimizer, RAM timings, GPU undervolting (risk 2); BIOS updates and Intel's 13th/14th-gen fix (risk 3); and a laptop guide.
- **Myths**: popular tweaks that failed the check (DNS for ping, timer resolution, registry cleaners, debloating for FPS, disabling cores or security features…) are explained instead of offered.

**Review & apply all** shows the list first and can create a System Restore point (it tells you if Windows skips it). The Hardware page also reports each GPU's and network adapter's interrupt mode (MSI), read-only. Reports include every change the app made.

The app never touches Windows Update, Defender, SmartScreen, Secure Boot, TPM, Memory Integrity, CPU security mitigations, UAC or anti-cheat (rule 6 of the spec).

Some checks (like a drive's SMART data) need administrator rights and are skipped otherwise; the Health page lists them.

## Command line (advanced)

`potu.exe` is the same scanner without a window:

```
potu report --format html --out report.html
potu report --format json --out report.json
potu health
potu inventory --psu "Corsair RM850x 850W"
potu tweaks
potu apply mouse.disable-acceleration
potu changes
potu undo all
potu --help
```

Exit code 3 means "fix stability before tuning". Logs go to `%LOCALAPPDATA%\Port of Tweaks Util\logs`, reports to `Documents\Port of Tweaks Util`.

## For developers

Requires the .NET 10 SDK.

```
dotnet build Tweaker.slnx
dotnet test Tweaker.slnx
dotnet publish src/Tweaker.Gui -c Release -r win-x64 -o publish/win-x64
dotnet publish src/Tweaker.Cli -c Release -r win-x64 -o publish/win-x64
```

| Project | Role |
|---|---|
| `Tweaker.Core` | Models, health rules, tweak catalog and engine, report formatting. No OS access; unit-tested. |
| `Tweaker.Probes` | Read-only collectors (WMI, registry reads, Win32 queries, event log). |
| `Tweaker.Apply` | The only code that writes settings: providers, change log file, admin helper. |
| `Tweaker.Gui` | WPF app, `PortOfTweaksUtil.exe`. |
| `Tweaker.Cli` | Command-line app, `potu.exe`. |
| `Tweaker.Tests` | xUnit tests for Core. |

## License

MIT.
