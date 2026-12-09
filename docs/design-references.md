# Design references

Hone, EXM Tweaks and Hellzerg Optimizer are used as sources of feature and UI ideas, filtered the same way. Sections below.

# Design reference: Hone

Hone (hone.gg) is used as a source of feature and UI ideas, under one filter:

> **An idea is taken only if it moves the user toward the lowest latency and highest FPS (including 1% / 0.1% lows) on their own PC, and that can be measured.**

Everything taken still obeys the product rules: measured before recommended, journaled, revertible, nothing from rule 6 touched. Hone is a reference for *what to build and how it looks*, not for which tweaks are true — tweak claims are verified independently before entering the catalog.

Researched 2026-12-05 from hone.gg (home, get-started, premium, research pages). Hone's support-site optimization catalogue was unavailable (404), so no Hone tweak list is used.

## Taken (serves FPS / latency directly)

| Idea from Hone | Why it helps FPS/latency | How it lands here | Milestone |
|---|---|---|---|
| **Game picker as the main entry point** (searchable library, per-game page) | FPS/latency work is per game: the bottleneck, presentation mode and the right frame cap all differ by title | Home = health status + "Pick a game". Per-game page shows bottleneck hint, top 3 actions, A/B history | 3 (CLI: `--game <exe>`), GUI later |
| **Baseline → change → compare, 3–5 runs each side** | The only way to know a change raised FPS or cut latency, not just moved noise | A/B workflow on PresentMon: avg FPS, 1% / 0.1% lows, frametime variance, presentation mode, plus run-to-run noise band. Inside noise → "no measurable gain, revert?" | 3 |
| **Short fixed benchmark + FPS / frametime graph** | Makes the A/B loop fast enough that users actually run it | "Capture N seconds" with a live frametime graph; results saved per game | 3 |
| **Per-game session mode** (applied at game launch, restored at game exit) | Keeps game-only changes from costing idle power or desktop behaviour, so aggressive-but-measured settings become acceptable | Journal entry type `session`: auto-reverts on game exit, and on next tool launch if the tool crashed mid-session | 3 |
| **Background rules: lower priority of non-game processes while playing** | Can improve 1% / 0.1% lows on CPU-bound systems | Priority *lowering* only, per process, A/B tested. No terminating processes, suspending threads or stopping services | 3 |
| **Protected-process exclusion list** (anti-cheat, security, Windows, recording tools) | Prerequisite for any session rule: breaking anti-cheat or the capture tool ends the session entirely | `data/protected-processes.json`; the engine refuses any rule that matches it (enforces rule 6) | 3 |
| **Per-game presets** | The largest latency wins are in-game: Reflex / Anti-Lag 2, frame cap below refresh with VRR, fullscreen vs borderless | Per-game *guidance* pages, verified with PresentMon presentation mode. Tool does not write game config files at first | 4 |
| **CPU core steering on dual-CCD AMD** (Hone: "Disable Second CCD", "Core Parking") | On dual-CCD X3D parts, a game on the wrong CCD loses FPS | Check AMD's prerequisites first (Balanced plan, chipset driver, Game Mode, Game Bar). Affinity to the V-Cache CCD offered only if parking is shown not to work for that game, and A/B tested | 3 (diagnosed case only) |
| **Session report** (what changed at launch vs during play) | Lets the user tie a FPS/latency change to a specific action | Session view in the Changes page, plus a section in the exported report | 3 |
| **Side-effect tags** (Hone: "Power Hungry") | Many FPS/latency changes cost power, heat or noise; users should trade knowingly | Tags `power`, `thermals`, `noise` beside the evidence and risk badges | 2 |
| **Shader cache clear** (one of Hone's Boost-Ups) | Can fix shader-related stutter (0.1% lows) | Only when stutter is diagnosed as shader-related; warn that the first run recompiles | 2 |

## Not taken (no measurable FPS/latency benefit, or it conflicts with the rules)

| Idea from Hone | Reason |
|---|---|
| One-click Power Mode applying all recommendations | Rule 5. Unmeasured batches hide which change helped or hurt |
| Free tier capped by number of optimizations | Rewards applying many tweaks, not effective ones |
| Disable CPU 0 / disable SMT | On the "Why we don't do this" list; no general measured gain |
| Terminate processes / suspend threads / stop services during play | Risk of breaking anti-cheat, audio, capture, input software; priority lowering covers the measurable part |
| Disable Xbox services | Breaks Game Bar, which AMD X3D core parking depends on |
| Global timer resolution, blanket MSI mode, TCP/UDP "ping" tweaks | Folklore or situational; MSI mode only for a diagnosed device |
| Hone's own NVIDIA driver build | Official WHQL vendor drivers only |
| Junk cleaner, defrag, recent-documents cleanup | No FPS/latency effect; defragging SSDs adds wear |
| "Fix Defender" items | Rule 6 |
| Account sign-in and cloud sync | Rule 7; local settings export (milestone 5) instead |
| Headline % gains from one test system | The tool only shows numbers measured on the user's PC |

---

# Design reference: EXM Tweaks

Researched 2026-12-05. No official feature documentation or screenshots were found: only third-party promo pages, Trustpilot reviews and copies of its batch script. Its advertised features ("Zero Input Delay", "FPS Boost", "Network Fix", "Win Debloat") are bundles with no published mechanism or measurement, so none are taken as tweaks.

| Idea | Decision |
|---|---|
| Dark, sidebar-and-cards gaming look | **Taken as general style only** (original design, no EXM branding or assets) |
| Restore point before changes (its free script does this) | **Already planned**: restore point before risky batches *plus* our own per-change journal |
| One-click bundles named by outcome ("FPS Boost") | **Rejected**: hides which change did what; rule 5 |
| No revert after changes (a recurring review complaint) | **Counter-example**: every change here records the original and has Undo |

---

# Design reference: Hellzerg Optimizer

github.com/hellzerg/optimizer, **GPL-3.0**. This project is MIT, so **ideas only: no code, text or assets are copied**. Researched 2026-12-05 from its README, LICENSE, FAQ.md and AUTOMATION.md. It is mainly a privacy/debloat/maintenance tool, so few features pass the FPS/latency filter.

## Taken

| Idea | Why it fits | How it lands here | Milestone |
|---|---|---|---|
| **JSON templates + silent apply** (`/config=template.json`) | Lets a user re-apply their *measured* winners after a Windows reinstall or on a second PC | Export the list of kept changes (with their A/B results) to JSON; import shows a preview, then applies one at a time with verify and undo. Never unattended without the preview | 5 (settings import/export) |
| **Startup manager** | Fewer background apps can help 1% lows on CPU-bound systems | Disable (never delete) a startup entry, journaled and undoable, followed by an A/B test. How Task Manager stores "disabled" is undocumented, so it ships as `needs_verification` until tested on a real machine | 2 |
| **Latency check ("pinger")** | Network latency matters for online games | Done properly in milestone 3: idle vs loaded latency (bufferbloat), with the explanation that loaded spikes are fixed by router SQM, not Windows | 3 |
| **Multilingual UI** | "Any user" includes non-English speakers | All UI strings moved to resource files so translations can be added | 5 |
| **Per-feature warnings about what breaks** (its FAQ: Game Bar, Xbox, sign-in, pen, clipboard) | Users should know side effects before applying | Our catalog's `blocked_when` + side-effect tags; e.g. Game Bar/Xbox services are never touched because AMD X3D core parking depends on them | 2 |

## Not taken

| Idea | Reason |
|---|---|
| Stop automatic Windows Update | Rule 6 |
| Disable "unnecessary" services, Xbox/Game Bar, telemetry, Cortana, OneDrive | No measured FPS/latency gain; Game Bar is needed for X3D parking; risk of breaking games and sign-in (its own FAQ says so) |
| Disable HPET, svchost splitting and other "advanced tweaks" | Folklore / negligible on modern platforms; on our "Why we don't do this" list |
| Change DNS to "improve ping" | DNS only affects name lookup; on our "Why we don't do this" list |
| Registry fixes, system/browser cleaner | No FPS/latency effect; cleaners are on the "Why we don't do this" list |
| HOSTS editor, environment variables, context-menu integrator, file-lock tool, apps downloader | Useful utilities, but unrelated to FPS/latency |
| UWP app uninstaller | Allowed later only as user-selected Appx removal with a list shown first; low priority because it doesn't affect FPS |

---

# UI notes from looking at the apps (2026-12-05)

| Seen in | UI idea | Decision |
|---|---|---|
| Hone (status pill in title bar), Hellzerg (Windows version line always visible) | Always-visible status | **Done**: header pill on every page (Healthy / Worth a look / Fix stability first), coloured by the scan result |
| Hellzerg | Grouped sections, two-column rows of label + purple on/off switch | **Milestone 2 Tweaks page**: same row layout, plus evidence and risk badges, "verify with" and an Undo per row. Not added earlier, to avoid switches that do nothing |
| Hone | Game library with cover-art cards, "Last played", Launch button | **Milestone 3**: per-game page for A/B tests. Use the game's own exe icon; never publishers' cover art |
| Hone | Presets picked with radio buttons ("Lite", "Power") | **Rejected**: bundles of unmeasured tweaks (rule 5) |
| Hone | Narrow icon-only menu | **Rejected for now**: text labels are clearer for non-technical users |
| EXM | No public screenshots found | Nothing to take beyond the general dark style |
