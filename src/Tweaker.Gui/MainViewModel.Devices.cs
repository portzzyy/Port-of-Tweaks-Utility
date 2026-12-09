using System.Collections.ObjectModel;
using System.Windows.Media;
using Tweaker.Apply;
using Tweaker.Core.Tweaks;
using Tweaker.Probes;

namespace Tweaker.Gui;

/// <summary>One button in a row's priority or CPU picker.</summary>
public sealed record DeviceChoiceVm(DeviceRowVm Row, string Kind, string Label, int? Value, bool IsCurrent);

public sealed class DeviceRowVm
{
    public required PciDevice Device { get; init; }
    public required Brush MsiBrush { get; init; }
    public required int CoreCount { get; init; }

    public string Name => Device.Name;
    public string ClassText => Device.PnpClass;
    public string Initial => Device.Name.Length > 0 ? Device.Name[..1].ToUpperInvariant() : "?";
    public bool MsiOn => Device.MsiSupported == true;
    public string MsiText => Device.MsiSupported switch
    {
        true => $"MSI{(Device.MessageLimit is int l ? $" · {l} message{(l == 1 ? "" : "s")}" : "")}",
        false => "Line-based",
        _ => "Driver default",
    };
    public bool DeclaresMsi => Device.MsiSupported is not null || Device.MessageLimit is not null;
    public string MsiNote => DeclaresMsi ? "" : "The driver doesn't declare MSI support. Turning it on may stop this device from working.";
    public bool HasMsiNote => MsiNote.Length > 0;
    public string PriorityText => "Priority: " + InterruptPriorityProvider.Label(Device.DevicePriority);
    public string AffinityText => "CPU: " + InterruptAffinityProvider.Label(Device.DevicePolicy, Device.AffinityMask);
    public bool IsEnabled => Device.Enabled;
    public bool CanDisable => Device.CanDisable;
    public string EnabledText => Device.Enabled ? "On" : "Off";

    public IReadOnlyList<DeviceChoiceVm> PriorityChoices =>
    [
        new(this, "priority", "Default", null, Device.DevicePriority is null),
        new(this, "priority", "Low", 1, Device.DevicePriority == 1),
        new(this, "priority", "Normal", 2, Device.DevicePriority == 2),
        new(this, "priority", "High", 3, Device.DevicePriority == 3),
    ];

    public IReadOnlyList<DeviceChoiceVm> CoreChoices
    {
        get
        {
            var single = Device.DevicePolicy == 4 && Device.AffinityMask is { } m && ulong.PopCount(m) == 1 ? (int)ulong.TrailingZeroCount(m) : -1;
            var list = new List<DeviceChoiceVm> { new(this, "core", "Windows decides", null, Device.DevicePolicy != 4) };
            for (var i = 0; i < Math.Min(CoreCount, 64); i++) list.Add(new(this, "core", $"CPU {i}", i, single == i));
            return list;
        }
    }
}

public sealed partial class MainViewModel
{
    public ObservableCollection<DeviceRowVm> DeviceRows { get; } = [];

    private string _devicesStatus = "";
    public string DevicesStatus { get => _devicesStatus; private set => Set(ref _devicesStatus, value); }

    public async Task LoadDevicesAsync()
    {
        DevicesStatus = "Reading devices…";
        List<PciDevice> list;
        try { list = await Task.Run(PciDevices.List); }
        catch (Exception ex) { DevicesStatus = $"Couldn't read devices: {ex.Message}"; return; }
        DeviceRows.Clear();
        var cores = Environment.ProcessorCount;
        foreach (var d in list)
            DeviceRows.Add(new DeviceRowVm
            {
                Device = d, CoreCount = cores,
                MsiBrush = GetBrush(d.MsiSupported switch { true => "Sev.Ok", false => "Sev.Warning", _ => "Muted" }),
            });
        DevicesStatus = $"{list.Count} PCI devices · {list.Count(d => d.MsiSupported == true)} in MSI mode. Changes need a restart, are recorded, and can be undone from Changes.";
    }

    private Task ApplyDeviceAsync(string tweakId, DeviceRowVm row, SettingValue value, string title) =>
        RunAsync(title, report =>
        {
            var ok = _engine!.Apply(Def(tweakId)!, new TweakTarget(row.Device.InstanceId, row.Name), Inventory!, report, value).Success;
            return ok;
        }).ContinueWith(_ => App.Current.Dispatcher.Invoke(() => _ = LoadDevicesAsync()));

    public Task ToggleMsiAsync(DeviceRowVm row) =>
        ApplyDeviceAsync("device.msi-mode", row, SettingValue.Of(row.MsiOn ? "0" : "1"), $"{(row.MsiOn ? "Turning off" : "Turning on")} MSI mode: {row.Name}");

    public Task SetChoiceAsync(DeviceChoiceVm c) => c.Kind == "priority"
        ? ApplyDeviceAsync("device.interrupt-priority", c.Row,
            c.Value is int p ? SettingValue.Of(p.ToString()) : SettingValue.Absent, $"Interrupt priority {c.Label}: {c.Row.Name}")
        : ApplyDeviceAsync("device.interrupt-affinity", c.Row,
            c.Value is int core ? SettingValue.Of($"4:{(1UL << core):x}") : SettingValue.Absent, $"Interrupt CPU {c.Label}: {c.Row.Name}");

    public Task ToggleDeviceEnabledAsync(DeviceRowVm row) =>
        ApplyDeviceAsync("device.enabled", row, SettingValue.Of(row.IsEnabled ? "Disabled" : "Enabled"), $"{(row.IsEnabled ? "Turning off" : "Turning on")}: {row.Name}");
}

public sealed class OtherDeviceVm
{
    public required PnpDevice Device { get; init; }
    public string Name => Device.Name;
    public string ClassText => Device.PnpClass;
    public string Note => Device.Note;
    public bool HasNote => Note.Length > 0;
    public bool IsEnabled => Device.Enabled;
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
}

public sealed partial class MainViewModel
{
    private List<PnpDevice> _otherDevices = [];
    public System.Collections.ObjectModel.ObservableCollection<OtherDeviceVm> OtherDeviceRows { get; } = [];

    private string _deviceSearch = "";
    public string DeviceSearch { get => _deviceSearch; set { if (Set2(ref _deviceSearch, value)) FillOtherDevices(); } }

    private string _otherDevicesStatus = "";
    public string OtherDevicesStatus { get => _otherDevicesStatus; private set => Set(ref _otherDevicesStatus, value); }

    public async Task LoadOtherDevicesAsync()
    {
        try { _otherDevices = await Task.Run(PciDevices.Disableable); }
        catch (Exception ex) { OtherDevicesStatus = $"Couldn't read devices: {ex.Message}"; return; }
        FillOtherDevices();
    }

    private void FillOtherDevices()
    {
        OtherDeviceRows.Clear();
        var q = DeviceSearch.Trim();
        foreach (var d in _otherDevices.Where(d => q.Length == 0 || d.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || d.PnpClass.Contains(q, StringComparison.OrdinalIgnoreCase)))
            OtherDeviceRows.Add(new OtherDeviceVm { Device = d });
        var off = _otherDevices.Count(d => !d.Enabled);
        OtherDevicesStatus = $"{_otherDevices.Count} devices you can turn off · {off} off. Timers, interrupt controller, storage, USB controllers, keyboard/mouse, graphics, TPM and Hyper-V are never listed.";
    }

    public Task ToggleOtherDeviceAsync(OtherDeviceVm row) =>
        RunAsync($"{(row.IsEnabled ? "Turning off" : "Turning on")}: {row.Name}", report =>
            _engine!.Apply(Def("device.enabled")!, new TweakTarget(row.Device.InstanceId, row.Name), Inventory!, report,
                SettingValue.Of(row.IsEnabled ? "Disabled" : "Enabled")).Success)
        .ContinueWith(_ => App.Current.Dispatcher.Invoke(() => _ = LoadOtherDevicesAsync()));
}
