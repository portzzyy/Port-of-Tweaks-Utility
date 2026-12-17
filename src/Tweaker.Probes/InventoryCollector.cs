using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Reflection;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using Tweaker.Core.Model;
using Tweaker.Core.Parsing;

namespace Tweaker.Probes;

/// <summary>
/// Collects the read-only inventory. Nothing here writes to the registry, services, power settings or devices.
/// </summary>
public static class InventoryCollector
{
    public const int EventLookbackDays = 30;

    public static SystemInventory Collect(Action<string> log, string? psu = null)
    {
        var ctx = new ProbeContext(log);
        var inv = new SystemInventory
        {
            CollectedAt = DateTimeOffset.Now,
            ToolVersion = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "dev",
            RanElevated = IsElevated(),
            PsuUserEntered = string.IsNullOrWhiteSpace(psu) ? null : psu.Trim(),
        };

        // The two slowest probes (GPU and the Store-app list start their own processes) run alongside the rest.
        var gpuTask = Task.Run(() => ctx.RunList("gpu", Gpus));
        var appsTask = Task.Run(() => ctx.RunList("installed Store apps", InstalledApps));

        inv.Os = ctx.Run("os", Os);
        inv.Chassis = ctx.Run("chassis", Chassis);
        inv.Cpu = ctx.Run("cpu", Cpu);
        inv.Board = ctx.Run("board+bios", Board);
        inv.Memory = ctx.Run("memory", Memory);
        inv.Disks = ctx.RunList("physical-disks", Disks);
        inv.Smart = ctx.RunList("drive SMART data", Smart);
        inv.Volumes = ctx.RunList("volumes", Volumes);
        inv.Displays = ctx.RunList("displays", Native.Displays);
        inv.Power = ctx.Run("power-plan", Native.ActivePowerScheme);
        try { inv.TimerResolution100ns = Native.CurrentTimerResolution(); } catch { /* ntdll export missing: leave unknown */ }
        inv.GraphicsSettings = ctx.Run("game-mode+hags", GraphicsSettings);
        inv.NetworkAdapters = ctx.RunList("network", Network);
        inv.AudioDevices = ctx.RunList("audio", Audio);
        inv.Gpus = gpuTask.GetAwaiter().GetResult();
        inv.Firmware = ctx.Run("firmware (boot mode, Secure Boot, TPM, Resizable BAR)", () => Firmware.Read(inv.Gpus));
        inv.StartupEntries = ctx.RunList("startup", Startup);
        inv.BackgroundSoftware = ctx.RunList("background-software", BackgroundSoftware);
        inv.Interrupts = ctx.RunList("interrupt modes (MSI)", () => Interrupts(inv));
        inv.InstalledApps = appsTask.GetAwaiter().GetResult();
        inv.Events = ctx.Run("event-log", Events);
        try { inv.DeviceProblems = DeviceProblems(); }
        catch (Exception e) { log?.Invoke("device problems: " + e.Message); }
        inv.UptimeDays = (int)TimeSpan.FromMilliseconds(Environment.TickCount64).TotalDays;
        inv.Probes = ctx.Results;
        return inv;
    }

    private static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static OsInfo Os()
    {
        var wmi = Wmi.Query(Wmi.Cimv2, "SELECT Caption, OSArchitecture FROM Win32_OperatingSystem").FirstOrDefault();
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return new OsInfo(
            wmi?.Str("Caption"),
            key?.GetValue("DisplayVersion") as string,
            Environment.OSVersion.Version.Build,
            key?.GetValue("UBR") is int ubr ? ubr : null,
            key?.GetValue("EditionID") as string,
            wmi?.Str("OSArchitecture"));
    }

    private static ChassisInfo Chassis()
    {
        var codes = Wmi.Query(Wmi.Cimv2, "SELECT ChassisTypes FROM Win32_SystemEnclosure")
            .SelectMany(r => r.IntArray("ChassisTypes")).Distinct().ToList();
        bool? battery;
        try { battery = Wmi.Query(Wmi.Cimv2, "SELECT Name FROM Win32_Battery").Count > 0; }
        catch { battery = null; }
        return Parse.Chassis(codes, battery);
    }

    private static CpuInfo? Cpu()
    {
        var rows = Wmi.Query(Wmi.Cimv2, "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation, VirtualizationFirmwareEnabled FROM Win32_Processor");
        if (rows.Count == 0) return null;
        var first = rows[0];
        var manufacturer = first.Str("Manufacturer");

        byte[]? microcode = null;
        using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            microcode = k?.GetValue("Update Revision") as byte[];
        var (raw, interp) = Parse.Microcode(microcode, manufacturer);

        var (hybrid, l3) = Native.CpuTopology();
        return new CpuInfo(
            first.Str("Name"), manufacturer,
            PositiveOrNull(rows.Sum(r => r.Int("NumberOfCores") ?? 0)),
            PositiveOrNull(rows.Sum(r => r.Int("NumberOfLogicalProcessors") ?? 0)),
            first.Int("MaxClockSpeed"), hybrid, l3, raw, interp,
            PositiveOrNull(first.Int("L2CacheSize") ?? 0), PositiveOrNull(first.Int("L3CacheSize") ?? 0),
            first.Str("SocketDesignation"), first.Bool("VirtualizationFirmwareEnabled"), HypervisorPresent());
    }

    private static int? PositiveOrNull(int v) => v > 0 ? v : null;

    // When Windows' own hypervisor runs (VBS, WSL2, Hyper-V), Win32_Processor reports firmware virtualization as
    // false even though it's on, so the hypervisor flag is read too.
    private static bool? HypervisorPresent()
    {
        try { return Wmi.Query(Wmi.Cimv2, "SELECT HypervisorPresent FROM Win32_ComputerSystem").FirstOrDefault()?.Bool("HypervisorPresent"); }
        catch { return null; }
    }

    /// <summary>The card's four-digit subkey under the display class key ("0000"), where its driver settings live.</summary>
    private static string? DriverKey(string? name)
    {
        if (name is null) return null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)) ?? [])
            {
                using var k = cls!.OpenSubKey(sub);
                if (string.Equals(k?.GetValue("DriverDesc") as string, name, StringComparison.OrdinalIgnoreCase)) return sub;
            }
        }
        catch { /* not readable: driver settings are not offered */ }
        return null;
    }

    /// <summary>
    /// Dedicated video memory from the display driver's class key. Win32_VideoController.AdapterRAM is a 32-bit
    /// value and caps at 4 GB, so it's not used.
    /// </summary>
    private static long? Vram(string? name)
    {
        if (name is null) return null;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return null;
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(sub);
                if (!string.Equals(k?.GetValue("DriverDesc") as string, name, StringComparison.OrdinalIgnoreCase)) continue;
                switch (k!.GetValue("HardwareInformation.qwMemorySize"))
                {
                    case long q when q > 0: return q;
                    case byte[] b when b.Length >= 8: return BitConverter.ToInt64(b, 0);
                }
                switch (k.GetValue("HardwareInformation.MemorySize"))
                {
                    case int d when d != 0: return (uint)d;
                    case byte[] b when b.Length >= 4: return BitConverter.ToUInt32(b, 0);
                }
            }
        }
        catch { /* not readable: shown as unknown */ }
        return null;
    }

    private static List<AudioDeviceInfo> Audio() =>
        Wmi.Query(Wmi.Cimv2, "SELECT Name, Manufacturer, Status FROM Win32_SoundDevice")
            .Select(r => new AudioDeviceInfo(r.Str("Name"), r.Str("Manufacturer"), r.Str("Status")))
            .DistinctBy(a => a.Name).ToList();

    private static List<GpuInfo> Gpus() =>
        Wmi.Query(Wmi.Cimv2, "SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController")
            .Select(r =>
            {
                var pnp = r.Str("PNPDeviceID");
                return new GpuInfo(r.Str("Name"), Parse.GpuVendor(pnp, r.Str("Name")), r.Str("DriverVersion"),
                    Parse.CimDate(r.Str("DriverDate")), pnp, pnp?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) ?? false,
                    Vram(r.Str("Name")), pnp is not null && (pnp.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) ? PcieLink.Read(pnp) : null,
                    DriverKey(r.Str("Name")));
            }).ToList();

    private static BoardInfo Board()
    {
        var b = Wmi.Query(Wmi.Cimv2, "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Wmi.Query(Wmi.Cimv2, "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        return new BoardInfo(b?.Str("Manufacturer"), b?.Str("Product"), bios?.Str("Manufacturer"),
            bios?.Str("SMBIOSBIOSVersion"), Parse.CimDate(bios?.Str("ReleaseDate")));
    }

    private static MemoryInfo Memory()
    {
        var modules = Wmi.Query(Wmi.Cimv2,
                "SELECT BankLabel, DeviceLocator, Capacity, Manufacturer, PartNumber, Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory")
            .Select(r => new MemoryModule(r.Str("BankLabel"), r.Str("DeviceLocator"), r.Long("Capacity"), r.Str("Manufacturer"),
                r.Str("PartNumber"), r.Int("Speed"), r.Int("ConfiguredClockSpeed"), Parse.MemoryGeneration(r.Int("SMBIOSMemoryType"))))
            .ToList();

        int? slots = null;
        try
        {
            // Use = 3 is "System memory" in Win32_PhysicalMemoryArray.
            var arrays = Wmi.Query(Wmi.Cimv2, "SELECT MemoryDevices, Use FROM Win32_PhysicalMemoryArray").Where(r => r.Int("Use") == 3).ToList();
            var sum = arrays.Sum(r => r.Int("MemoryDevices") ?? 0);
            slots = sum > 0 ? sum : null;
        }
        catch { /* slot count stays unknown */ }
        return new MemoryInfo(slots, modules);
    }

    private static List<PhysicalDiskInfo> Disks() =>
        Wmi.Query(Wmi.Storage, "SELECT FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk")
            .Select(r => new PhysicalDiskInfo(r.Str("FriendlyName"), Parse.StorageMediaType(r.Int("MediaType")),
                Parse.StorageBusType(r.Int("BusType")), r.Long("Size"), Parse.StorageHealth(r.Int("HealthStatus"))))
            .ToList();

    private static List<SmartStatus> Smart() =>
        Wmi.Query(Wmi.RootWmi, "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus")
            .Select(r => new SmartStatus(r.Str("InstanceName"), r.Bool("PredictFailure") ?? false))
            .ToList();

    private static List<VolumeInfo> Volumes() =>
        DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => new VolumeInfo(d.RootDirectory.FullName, string.IsNullOrEmpty(d.VolumeLabel) ? null : d.VolumeLabel,
                d.DriveFormat, d.TotalSize, d.AvailableFreeSpace))
            .ToList();

    private static GraphicsSettingsInfo GraphicsSettings()
    {
        int? hags, gameMode;
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
            hags = k?.GetValue("HwSchMode") is int h ? h : null;
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\GameBar"))
            gameMode = k?.GetValue("AutoGameModeEnabled") is int g ? g : null;
        return new GraphicsSettingsInfo(hags, gameMode);
    }

    private static List<NetworkAdapterInfo> Network() =>
        Wmi.Query(Wmi.StandardCimv2,
                "SELECT Name, InterfaceDescription, NdisPhysicalMedium, MediaConnectState, ReceiveLinkSpeed, DriverVersionString, DriverDate FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE")
            .Select(r => new NetworkAdapterInfo(
                r.Str("Name"), r.Str("InterfaceDescription"),
                Parse.NetworkKind(r.Int("NdisPhysicalMedium"), r.Str("InterfaceDescription")),
                r.Int("MediaConnectState") switch { 1 => true, 2 => false, _ => null },
                r.Long("ReceiveLinkSpeed"), r.Str("DriverVersionString"), Parse.IsoDate(r.Str("DriverDate"))))
            .ToList();

    private static List<StartupEntry> Startup()
    {
        var list = new List<StartupEntry>();
        void FromKey(RegistryKey root, string path, string label)
        {
            using var k = root.OpenSubKey(path);
            if (k is null) return;
            foreach (var name in k.GetValueNames())
                list.Add(new StartupEntry(label, name, k.GetValue(name)?.ToString() ?? ""));
        }
        FromKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Registry · just you");
        FromKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "Registry · all users");
        FromKey(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Registry · all users (32-bit)");

        foreach (var (folder, label) in new[]
                 {
                     (Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Startup folder · just you"),
                     (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Startup folder · all users"),
                 })
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
            foreach (var f in Directory.EnumerateFiles(folder).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                list.Add(new StartupEntry(label, Path.GetFileNameWithoutExtension(f), f));
        }
        return list;
    }

    /// <summary>
    /// Reads whether each GPU and physical network adapter declares message-signaled interrupts (MSI), from
    /// HKLM\SYSTEM\CurrentControlSet\Enum\{device}\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties.
    /// Read-only: the spec only allows changing it for a device that latency data implicates.
    /// </summary>
    private static List<InterruptInfo> Interrupts(SystemInventory inv)
    {
        var devices = inv.Gpus.Where(g => g.IsPhysical && g.PnpDeviceId is not null)
            .Select(g => (Name: g.Name ?? "GPU", Kind: "GPU", Pnp: g.PnpDeviceId!)).ToList();
        try
        {
            devices.AddRange(Wmi.Query(Wmi.StandardCimv2, "SELECT InterfaceDescription, PnPDeviceID FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE")
                .Where(r => r.Str("PnPDeviceID") is not null)
                .Select(r => (Name: r.Str("InterfaceDescription") ?? "Network adapter", Kind: "Network", Pnp: r.Str("PnPDeviceID")!)));
        }
        catch { /* network list optional */ }

        var list = new List<InterruptInfo>();
        // Windows exposes several interfaces (e.g. Wi-Fi Direct) for one physical card; report each device once.
        foreach (var (name, kind, pnp) in devices.DistinctBy(d => d.Pnp, StringComparer.OrdinalIgnoreCase))
        {
            using var k = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Enum\{pnp}\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties");
            var mode = k?.GetValue("MSISupported") switch
            {
                1 => "MSI",
                0 => "Line-based",
                _ => "Not declared",
            };
            list.Add(new InterruptInfo(name, kind, mode, k?.GetValue("MessageNumberLimit") is int lim ? lim : null));
        }
        return list;
    }

    /// <summary>Store apps for the current user, via the documented Get-AppxPackage cmdlet. Read-only.</summary>
    private static List<InstalledApp> InstalledApps()
    {
        var psi = new ProcessStartInfo(Tweaker.Core.SystemTool.At("powershell.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command",
                     // Friendly names come from the Start menu list (Get-StartApps), matched by package family name.
                     "$n=@{}; try { Get-StartApps | ForEach-Object { $f=($_.AppID -split '!')[0]; if (-not $n.ContainsKey($f)) { $n[$f]=$_.Name } } } catch {}; " +
                     "Get-AppxPackage | Where-Object { -not $_.IsFramework } | ForEach-Object { [pscustomobject]@{ " +
                     "Name=$_.Name; PackageFullName=$_.PackageFullName; InstallLocation=$_.InstallLocation; PackageFamilyName=$_.PackageFamilyName; " +
                     "NonRemovable=[bool]$_.NonRemovable; SignatureKind=[string]$_.SignatureKind; DisplayName=$n[$_.PackageFamilyName] } } | ConvertTo-Json -Compress" })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start PowerShell.");
        var json = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { p.Kill(); throw new TimeoutException("Listing apps took too long."); }
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return items.Select(e => new InstalledApp(
                e.GetProperty("Name").GetString() ?? "",
                e.GetProperty("PackageFullName").GetString() ?? "",
                e.TryGetProperty("InstallLocation", out var loc) ? loc.GetString() : null,
                e.TryGetProperty("PackageFamilyName", out var fam) ? fam.GetString() : null,
                e.TryGetProperty("DisplayName", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString() : null,
                e.TryGetProperty("NonRemovable", out var nr) && nr.ValueKind == JsonValueKind.True,
                e.TryGetProperty("SignatureKind", out var sk) && string.Equals(sk.GetString(), "System", StringComparison.OrdinalIgnoreCase)))
            .Where(a => a.Name.Length > 0).ToList();
    }

    private sealed record KnownSoftwareFile(List<KnownSoftware> Entries);
    private sealed record KnownSoftware(string Name, string Category, List<string> Processes, string? Note);

    private static List<DetectedSoftware> BackgroundSoftware()
    {
        using var stream = typeof(InventoryCollector).Assembly.GetManifestResourceStream("known-software.json")
                           ?? throw new InvalidOperationException("known-software.json resource missing");
        var known = JsonSerializer.Deserialize<KnownSoftwareFile>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p) running.Add(p.ProcessName);

        var found = new List<DetectedSoftware>();
        foreach (var e in known.Entries)
        {
            var hit = e.Processes.FirstOrDefault(running.Contains);
            if (hit is not null) found.Add(new DetectedSoftware(e.Name, e.Category, hit, e.Note));
        }
        return found;
    }

    private static EventSummary Events()
    {
        const long lookbackMs = EventLookbackDays * 24L * 60 * 60 * 1000;
        string time = $"TimeCreated[timediff(@SystemTime) <= {lookbackMs}]";

        int wheaErr = 0, wheaWarn = 0;
        foreach (var e in Read($"*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and {time}]]"))
            using (e)
            {
                if (e.Level is 1 or 2) wheaErr++;
                else if (e.Level == 3) wheaWarn++;
            }

        var bugchecks = new List<(DateTime When, string Text)>();
        foreach (var e in Read($"*[System[(EventID=1001) and {time}]]"))
            using (e)
            {
                var provider = e.ProviderName ?? "";
                if (!provider.Contains("WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase) &&
                    !provider.Equals("BugCheck", StringComparison.OrdinalIgnoreCase)) continue;
                string text;
                try { text = e.FormatDescription() ?? ""; } catch { text = ""; }
                bugchecks.Add((e.TimeCreated ?? DateTime.MinValue, text.Length > 300 ? text[..300] + "…" : text));
            }

        var kp41 = 0;
        foreach (var e in Read($"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41) and {time}]]"))
            using (e) kp41++;

        // 4101: "Display driver stopped responding and has successfully recovered."
        var resets = 0;
        foreach (var e in Read($"*[System[Provider[@Name='Display'] and (EventID=4101) and {time}]]"))
            using (e) resets++;

        // disk 7: bad block; disk 51: error during a paging operation.
        var diskErrors = 0;
        foreach (var e in Read($"*[System[Provider[@Name='disk'] and (EventID=7 or EventID=51) and {time}]]"))
            using (e) diskErrors++;

        // The first value of an Application Error 1000 event is the program's file name.
        var crashed = new List<string>();
        foreach (var e in Read($"*[System[Provider[@Name='Application Error'] and (EventID=1000) and {time}]]", "Application"))
            using (e)
                if (e.Properties.Count > 0 && e.Properties[0].Value is string app) crashed.Add(app);
        var crashes = crashed.GroupBy(a => a, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AppCrash(g.Key, g.Count())).OrderByDescending(c => c.Count).ToList();

        var ordered = bugchecks.OrderByDescending(b => b.When).ToList();
        return new EventSummary(EventLookbackDays, wheaErr, wheaWarn, ordered.Count, kp41,
            ordered.Count > 0 ? new DateTimeOffset(ordered[0].When) : null,
            ordered.Take(3).Select(b => $"- {b.When:yyyy-MM-dd HH:mm}: {b.Text.ReplaceLineEndings(" ")}").ToList(),
            resets, diskErrors, crashes);
    }

    // Code 22 is a device someone disabled on purpose, so it isn't a problem.
    private static List<DeviceProblem> DeviceProblems() =>
        Wmi.Query(Wmi.Cimv2, "SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0 AND ConfigManagerErrorCode <> 22")
            .Select(r => new DeviceProblem(r.Str("Name") ?? "Unknown device", r.Int("ConfigManagerErrorCode") ?? 0))
            .ToList();

    private static IEnumerable<EventRecord> Read(string xpath, string log = "System")
    {
        var query = new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true };
        using var reader = new EventLogReader(query);
        for (var rec = reader.ReadEvent(); rec is not null; rec = reader.ReadEvent())
            yield return rec;
    }
}
