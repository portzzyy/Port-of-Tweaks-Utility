# Port of Tweaks Util

A free app that helps your Windows PC run smoother in games: more frames per second and less delay.

It works on Windows 10 (22H2) and Windows 11. It checks your PC, explains each change in plain words, and saves your old setting so you can undo it. It has no "optimize everything" button and does not track you.

## How to get it

1. Go to the [Releases page](https://github.com/portzzyy/Port-of-Tweaks-Utility/releases).
2. Download **win-x64** (most PCs, Intel or AMD) or **win-arm64** (ARM PCs).
3. Unzip it anywhere and run `PortOfTweaksUtil.exe`. There is nothing to install.

Windows may say "Windows protected your PC" because the app is not code-signed. Click **More info**, then **Run anyway**, only if you downloaded it from here.

This is an early version. It has automated tests, but it has not been tried on a freshly set up PC.

## What it can do

- **Check your PC:** find crashes, failing drives, slow memory or a wrong screen refresh rate. Fix those first.
- **Change settings:** switches for Windows, graphics, power, network, privacy, browsers and more.
- **Tidy up:** see what is running or starting with Windows, clean files and repair Windows.
- **Get apps:** install useful programs.
- **Learn:** step-by-step guides for things the app doesn't change itself, like BIOS settings.
- **Undo:** the Changes page lists what you changed.

Your settings and history are saved in the `Data` folder next to the app.

## Before you flip a switch

Each one says how sure we are that it helps:

- **Documented:** the maker, such as Microsoft, describes it.
- **Measurable:** you can test it yourself.
- **Not recommended:** no solid proof. Test it before keeping it.

Some switches **make your PC less safe**, for example turning off automatic updates, Defender protection, SmartScreen, the permission prompt (UAC) or Memory Integrity. Some can use more battery, run hotter or turn off features you use. Read the side effects first. Nothing changes unless you choose it.

Cleaning files and removing apps can't be undone.

The switches do not touch Secure Boot, TPM, processor security fixes or anti-cheat.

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
