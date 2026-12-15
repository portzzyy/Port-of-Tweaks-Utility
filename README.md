# Port of Tweaks Util

A portable tweaking tool for Windows 10 22H2 and Windows 11, aimed at lower latency and higher FPS. It checks your PC first, shows what each change does and how strong the evidence is, and records your old value so you can undo it. There is no "optimize everything" button and no telemetry.

## For users

**Requirements:** Windows 10 22H2 or Windows 11. No installation and no .NET needed. Scanning needs no admin rights; changes that do will ask for permission.

1. Download a zip from the [Releases page](https://github.com/portzzyy/Port-of-Tweaks-Utility/releases): **win-x64** for Intel and AMD PCs, **win-arm64** for ARM PCs.
2. Unzip it to a folder you can write to.
3. Run `PortOfTweaksUtil.exe`.

The programs are not code-signed yet, so Windows may show "Windows protected your PC". Click **More info → Run anyway** only if you downloaded the file from this repository.

This is an early version. It has automated tests, but has not been tried on a clean PC.

It is portable: the change log, logs and reports stay in the `Data` folder next to the program.

### What's in it

| Page | What it does |
|---|---|
| Dashboard | Health check, with the most serious findings first. |
| Hardware | CPU, GPU, memory, drives, displays and network adapters. |
| Background, Startup | Overlays, RGB tools and startup entries. |
| Tweaks | Switches for Windows, GPU, power, storage, network, devices, timers, services, registry and kernel, privacy, debloat and browsers, with PC and laptop views. |
| Repair, Cleaner, Hosts | Repair tools, file cleanup and a hosts file editor. |
| Changes | What the app has changed, with Undo. |
| Apps, Guides | Useful programs to install, and steps for things the app doesn't change itself, such as BIOS settings. |
| Report | Save the results as HTML, Markdown or JSON. |

If the health check finds crashes, hardware errors or a failing drive, fix those before tuning.

### How tweaks work

1. The app reads your current value and saves it to the change log.
2. It makes the change.
3. It reads the value back. If the change didn't take, it restores the old one.

Some one-off actions, such as cleaning files or removing an app, can't be undone.

Each tweak has an evidence level:

- **Documented:** described by the vendor, such as Microsoft.
- **Measurable:** you can test the effect yourself, and each tweak says how.
- **Not recommended:** there is no solid proof that it helps. Test it before keeping it.

### Read before switching these

The app includes switches that **turn off Windows protections**: automatic updates and update services, Defender real-time and cloud protection, SmartScreen, the UAC prompt, and Memory Integrity. They leave your PC less safe. None of them is applied unless you choose it.

Other changes can cost battery life, raise temperatures or remove features you use, including disabling services. Each tweak lists its side effects.

The app's switches do not touch Secure Boot, TPM, CPU security mitigations or anti-cheat.

The app works offline for scanning. Features such as installing apps and the latency test use your internet connection.

## Command line (advanced)

`potu.exe` is the same tool without a window:

```
potu report --format html --out report.html
potu health
potu tweaks
potu apply mouse.disable-acceleration
potu changes
potu undo all
potu --help
```

Exit code 3 means "fix stability before tuning".

## For developers

Requires the .NET 10 SDK.

```
dotnet build Tweaker.slnx
dotnet test Tweaker.slnx
dotnet publish src/Tweaker.WinUI -c Release -r win-x64 -p:Platform=x64 -o publish/win-x64   # use win-arm64 / ARM64 for ARM
dotnet publish src/Tweaker.Cli -c Release -r win-x64 -o publish/win-x64
```

| Project | Role |
|---|---|
| `Tweaker.Core` | Models, health rules, tweak catalog and report formatting. No OS access. |
| `Tweaker.Probes` | Read-only collectors. |
| `Tweaker.Apply` | The only code that writes settings. |
| `Tweaker.WinUI` | The app, `PortOfTweaksUtil.exe` (WinUI 3). Not in the solution file; publish it with the command above. |
| `Tweaker.Cli` | Command-line app, `potu.exe`. |
| `Tweaker.Tests` | xUnit tests. |

## License

MIT.
