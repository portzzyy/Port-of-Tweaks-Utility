namespace Tweaker.Core.Model;

// Every field is nullable on purpose: VMs, locked-down PCs and odd drivers can hide any of them.
// Null means "unknown" and is rendered that way. Probes never substitute a guessed value.

public enum ProbeStatus { Ok, Unavailable, NeedsAdmin, Error }

public sealed record ProbeResult(string Probe, ProbeStatus Status, string? Message, long DurationMs);

public enum ChassisKind { Unknown, Desktop, Laptop }

public sealed class SystemInventory
{
    public DateTimeOffset CollectedAt { get; init; }
    public string ToolVersion { get; init; } = "";
    public bool RanElevated { get; init; }
    public string? PsuUserEntered { get; set; }

    public OsInfo? Os { get; set; }
    public ChassisInfo? Chassis { get; set; }
    public CpuInfo? Cpu { get; set; }
    public List<GpuInfo> Gpus { get; set; } = [];
    public BoardInfo? Board { get; set; }
    public MemoryInfo? Memory { get; set; }
    public List<PhysicalDiskInfo> Disks { get; set; } = [];
    public List<SmartStatus> Smart { get; set; } = [];
    public List<VolumeInfo> Volumes { get; set; } = [];
    public List<DisplayInfo> Displays { get; set; } = [];
    public PowerInfo? Power { get; set; }

    /// <summary>Current system timer resolution in 100 ns units (NtQueryTimerResolution). Null when it couldn't be read.</summary>
    public int? TimerResolution100ns { get; set; }
    public GraphicsSettingsInfo? GraphicsSettings { get; set; }
    public List<NetworkAdapterInfo> NetworkAdapters { get; set; } = [];
    public List<AudioDeviceInfo> AudioDevices { get; set; } = [];
    public FirmwareInfo? Firmware { get; set; }
    public List<StartupEntry> StartupEntries { get; set; } = [];
    public List<DetectedSoftware> BackgroundSoftware { get; set; } = [];
    public List<InterruptInfo> Interrupts { get; set; } = [];
    /// <summary>Store (Appx) apps installed for the current user. Used only to offer debloat choices.</summary>
    public List<InstalledApp> InstalledApps { get; set; } = [];
    public EventSummary? Events { get; set; }

    /// <summary>Devices Windows lists with an error code. Null when they couldn't be read.</summary>
    public List<DeviceProblem>? DeviceProblems { get; set; }

    /// <summary>Days since Windows last started its kernel afresh (Fast Startup shutdowns don't reset it).</summary>
    public int? UptimeDays { get; set; }

    /// <summary>A copy that pretends to be a different kind of machine, for showing the other device's tweaks as reference.</summary>
    public SystemInventory AsChassis(ChassisKind kind)
    {
        var copy = (SystemInventory)MemberwiseClone();
        copy.Chassis = new ChassisInfo(kind, [], Chassis?.HasBattery, "viewing as " + kind);
        return copy;
    }

    /// <summary>Outcome of each probe: lets the report say *why* something is unknown.</summary>
    public List<ProbeResult> Probes { get; set; } = [];
}

public sealed record OsInfo(string? Caption, string? DisplayVersion, int? Build, int? Ubr, string? EditionId, string? Architecture);

public sealed record ChassisInfo(ChassisKind Kind, IReadOnlyList<int> SmbiosChassisTypes, bool? HasBattery, string Basis);

public sealed record CpuInfo(
    string? Name,
    string? Manufacturer,
    int? Cores,
    int? LogicalProcessors,
    int? MaxClockMHz,
    bool? IsHybrid,
    int? L3CacheDomains,
    string? MicrocodeRevisionRaw,
    string? MicrocodeRevision,
    int? L2CacheKb = null,
    int? L3CacheKb = null,
    string? Socket = null,
    bool? VirtualizationInFirmware = null,
    bool? HypervisorRunning = null);

public sealed record GpuInfo(string? Name, string? Vendor, string? DriverVersion, DateOnly? DriverDate, string? PnpDeviceId, bool IsPhysical,
    long? VramBytes = null, string? PcieLink = null, string? DriverKey = null);

public sealed record AudioDeviceInfo(string? Name, string? Manufacturer, string? Status);

/// <summary>Largest memory window (BAR) the GPU got. With Resizable BAR on it covers all of the video memory; off, it's 256 MB.</summary>
public sealed record GpuBar(string Gpu, long? LargestBarBytes, long? VramBytes)
{
    public bool? ResizableBarOn => LargestBarBytes is not long b ? null
        : b >= 1L << 30 ? true   // anything at or above 1 GB is only possible with Resizable BAR
        : b <= 256L << 20 ? false
        : null;
}

public sealed record FirmwareInfo(string? BootMode, bool? SecureBootOn, string? Tpm, IReadOnlyList<GpuBar> GpuBars);

public sealed record BoardInfo(string? Manufacturer, string? Product, string? BiosVendor, string? BiosVersion, DateOnly? BiosDate);

public sealed record MemoryInfo(int? SlotCount, IReadOnlyList<MemoryModule> Modules);

public sealed record MemoryModule(
    string? BankLabel,
    string? DeviceLocator,
    long? CapacityBytes,
    string? Manufacturer,
    string? PartNumber,
    int? SpdSpeedMTs,
    int? ConfiguredSpeedMTs,
    string? Generation)
{
    /// <summary>
    /// Human-readable slot. Some boards report the same DeviceLocator (e.g. "DIMM 1") for every channel,
    /// so the bank label ("P0 CHANNEL A") is included whenever it adds information.
    /// </summary>
    public string SlotName =>
        (BankLabel, DeviceLocator) switch
        {
            (null or "", null or "") => "unknown slot",
            (null or "", var d) => d!,
            (var b, null or "") => b!,
            var (b, d) when d!.Contains(b!, StringComparison.OrdinalIgnoreCase) => d,
            var (b, d) => $"{b} / {d}",
        };
}

public sealed record PhysicalDiskInfo(string? Model, string? MediaType, string? BusType, long? SizeBytes, string? HealthStatus);

public sealed record SmartStatus(string? InstanceName, bool PredictFailure);

public sealed record VolumeInfo(string Root, string? Label, string? Format, long TotalBytes, long FreeBytes)
{
    public double FreePercent => TotalBytes > 0 ? 100.0 * FreeBytes / TotalBytes : 0;
}

public sealed record DisplayInfo(
    string DeviceName,
    string? MonitorName,
    bool IsPrimary,
    int? Width,
    int? Height,
    int? CurrentHz,
    int? MaxHzAtCurrentResolution,
    int? MaxHzAnyResolution);

public sealed record PowerInfo(Guid? ActiveSchemeGuid, string? ActiveSchemeName);

/// <summary>Raw registry values. Interpretation lives in <see cref="Health.Interpret"/>, so it can be audited in one place.</summary>
public sealed record GraphicsSettingsInfo(int? HwSchModeRaw, int? AutoGameModeEnabledRaw);

public sealed record NetworkAdapterInfo(
    string? Name,
    string? Description,
    string Kind,
    bool? Connected,
    long? LinkSpeedBps,
    string? DriverVersion,
    DateOnly? DriverDate);

/// <summary>How a device signals interrupts. Mode: "MSI", "Line-based" or "Not declared" (driver default).</summary>
public sealed record InterruptInfo(string Device, string Kind, string Mode, int? MessageLimit);

/// <summary>A Store app package: Name is the family name (e.g. Microsoft.BingNews), FullName includes version.</summary>
public sealed record InstalledApp(
    string Name,
    string FullName,
    string? InstallLocation,
    string? FamilyName = null,
    string? DisplayName = null,
    bool NonRemovable = false,
    bool IsSystem = false);

public sealed record StartupEntry(string Location, string Name, string Command);

public sealed record DetectedSoftware(string Name, string Category, string MatchedProcess, string? Note);

public sealed record EventSummary(
    int LookbackDays,
    int WheaErrors,
    int WheaWarnings,
    int Bugchecks,
    int UnexpectedShutdowns,
    DateTimeOffset? MostRecentBugcheck,
    IReadOnlyList<string> BugcheckSamples,
    int DisplayDriverResets = 0,
    int DiskErrors = 0,
    IReadOnlyList<AppCrash>? AppCrashes = null);

public sealed record AppCrash(string App, int Count);

/// <summary>A device with a Device Manager error code.</summary>
public sealed record DeviceProblem(string Name, int Code);
