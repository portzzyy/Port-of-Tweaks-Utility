using System.Collections.ObjectModel;
using System.IO;
using Tweaker.Core.Hosts;
using Tweaker.Core.Tweaks;

namespace Tweaker.Gui;

public sealed record HostsRowVm(HostsEntry Entry)
{
    public string Host => string.Join(", ", Entry.Hosts);
    public string Address => Entry.Address;
    public bool Enabled => Entry.Enabled;
    public string Kind => Entry.IsBlock ? "Blocked" : "Redirected";
    public string Comment => Entry.Comment ?? "";
    public bool HasComment => Entry.Comment is not null;
    public string Initial => Host.Length > 0 ? Host[..1].ToUpperInvariant() : "?";
}

public sealed partial class MainViewModel
{
    public ObservableCollection<HostsRowVm> HostsRows { get; } = [];

    private string _hostsContent = "";
    private string _hostsSummary = "";
    public string HostsSummary { get => _hostsSummary; private set => Set(ref _hostsSummary, value); }

    private string _hostsSearch = "";
    public string HostsSearch { get => _hostsSearch; set { if (Set2(ref _hostsSearch, value)) RefreshHosts(); } }

    private string _newHost = "";
    public string NewHost { get => _newHost; set => Set(ref _newHost, value); }

    private string _newAddress = "0.0.0.0";
    public string NewAddress { get => _newAddress; set => Set(ref _newAddress, value); }

    private string _hostsError = "";
    public string HostsError { get => _hostsError; private set => Set(ref _hostsError, value); }

    public int HostsChangeCount => _engine?.Changes().Count(c => c.IsActive && c.TweakId == "hosts.edit") ?? 0;

    public void RefreshHosts()
    {
        HostsRows.Clear();
        try { _hostsContent = File.Exists(HostsFile.DefaultPath) ? File.ReadAllText(HostsFile.DefaultPath) : ""; }
        catch (Exception ex) { HostsSummary = $"Couldn't read the hosts file: {ex.Message}"; return; }

        // Windows ships the file with commented-out examples (rhino.acme.com, localhost); they aren't entries anyone added.
        var entries = HostsFile.Parse(_hostsContent)
            .Where(e => e.Enabled || !e.Hosts.All(h => h == "localhost" || h.EndsWith("acme.com", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var q = HostsSearch.Trim();
        foreach (var e in entries.Where(e => q.Length == 0 || e.Hosts.Any(h => h.Contains(q, StringComparison.OrdinalIgnoreCase)) || e.Address.Contains(q)))
            HostsRows.Add(new HostsRowVm(e));
        var active = entries.Count(e => e.Enabled);
        HostsSummary = $"{entries.Count} entr{(entries.Count == 1 ? "y" : "ies")} · {active} active · {entries.Count - active} off" +
                       (HostsChangeCount > 0 ? $" · {HostsChangeCount} change{(HostsChangeCount == 1 ? "" : "s")} by this app (undo on Changes)" : "");
        Raise(nameof(HostsChangeCount));
    }

    private Task EditHostsAsync(string title, Func<string, string> edit)
    {
        HostsError = "";
        string updated;
        try { updated = edit(_hostsContent); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            RefreshHosts(); // puts a flipped switch back
            HostsError = ex.Message;
            return Task.CompletedTask;
        }
        return RunAsync(title, report =>
            _engine!.Apply(Def("hosts.edit")!, TweakTarget.System with { Label = "hosts file" }, Inventory!, report, SettingValue.Of(updated)).Success);
    }

    public async Task AddHostAsync(Func<string, bool> confirmWarning)
    {
        var host = NewHost.Trim();
        var address = string.IsNullOrWhiteSpace(NewAddress) ? "0.0.0.0" : NewAddress.Trim();
        var problem = HostsFile.Problem(address, host);
        if (problem is not null) { HostsError = problem; return; }
        if (HostsFile.Warning(host) is { } warning && !confirmWarning(warning)) return;
        if (HostsFile.Parse(_hostsContent).Any(e => e.Enabled && e.Hosts.Contains(host, StringComparer.OrdinalIgnoreCase)))
        { HostsError = $"{host} is already in the hosts file."; return; }
        await EditHostsAsync($"{(address == "0.0.0.0" ? "Blocking" : "Redirecting")} {host}", c => HostsFile.Add(c, address, host, "added by Port of Tweaks Util"));
        NewHost = "";
    }

    public int TelemetryPresetMissing =>
        HostsPresets.Apply(_hostsContent, HostsPresets.WindowsTelemetry).Added;

    public Task AddTelemetryPresetAsync() =>
        EditHostsAsync("Blocking Windows telemetry servers", c => HostsPresets.Apply(c, HostsPresets.WindowsTelemetry).Content);

    public Task SetHostEnabledAsync(HostsRowVm row, bool enabled) =>
        EditHostsAsync($"{(enabled ? "Turning on" : "Turning off")} {row.Host}", c => HostsFile.SetEnabled(c, row.Entry.LineIndex, enabled));

    public Task RemoveHostAsync(HostsRowVm row) =>
        EditHostsAsync($"Removing {row.Host}", c => HostsFile.Remove(c, row.Entry.LineIndex));
}
