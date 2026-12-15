using Tweaker.Core;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Navigation;
using Microsoft.Win32;
using Tweaker.Core.Reporting;
using Tweaker.Probes;

namespace Tweaker.Gui;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private UserSettings _settings => _vm.Settings;

    public MainWindow()
    {
        InitializeComponent();
        _vm.ShowIntro = false; // the launch animation replaces the old intro card; the scan starts straight away
        Icon = Logo.CreateWindowIcon();
        DataContext = _vm;
        SourceInitialized += (_, _) => UseDarkTitleBar();
        // Keep the newest step in view while an action runs.
        _vm.Activity.CollectionChanged += (_, _) => ActivityScroll?.ScrollToEnd();
        _vm.RefreshTweaks();
        _vm.RefreshSwatchesPublic();
        ThemeManager.Changed += () => UseDarkTitleBar();
        Loaded += async (_, _) =>
        {
            PlaySplash();
            // The scan runs on a background task while the animation plays, so the UI never waits on it.
            if (_vm.OptScanOnLaunch) await _vm.ScanAsync();
        };
    }

    // ---------- Launch animation (~1.6 s, never blocks the scan) ----------

    private void PlaySplash()
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        System.Windows.Media.Animation.DoubleAnimation Anim(double from, double to, double sec, double begin = 0, bool useEase = true) =>
            new(from, to, TimeSpan.FromSeconds(sec)) { BeginTime = TimeSpan.FromSeconds(begin), EasingFunction = useEase ? ease : null };

        // Waves drift sideways forever (they are wider than the scene and tile every 300 px); the boat sails in from the left.
        var driftBack = new System.Windows.Media.Animation.DoubleAnimation(0, 300, TimeSpan.FromSeconds(2.2)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        var driftFront = new System.Windows.Media.Animation.DoubleAnimation(0, -300, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        SplashWaveBackShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, driftBack);
        SplashWaveFrontShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, driftFront);
        SplashBoatShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, Anim(-200, 245, 0.8));
        var bob = new System.Windows.Media.Animation.DoubleAnimation(-4, 4, TimeSpan.FromSeconds(0.45)) { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
        SplashBoatTilt.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, bob);

        // Scene blinks out at 0.95 s, the name fades in, then the whole layer fades away into the Dashboard.
        SplashScene.BeginAnimation(OpacityProperty, Anim(1, 0, 0.22, 0.95, false));
        SplashTitle.BeginAnimation(OpacityProperty, Anim(0, 1, 0.3, 1.1, false));
        var done = Anim(1, 0, 0.28, 1.65, false);
        done.Completed += (_, _) => Splash.Visibility = Visibility.Collapsed;
        Splash.BeginAnimation(OpacityProperty, done);
    }

    // ---------- Intro ----------

    private async void OnStartFromIntro(object sender, RoutedEventArgs e)
    {
        if (SkipIntroBox.IsChecked == true)
        {
            _settings.SkipIntro = true;
            _settings.Save();
        }
        _vm.ShowIntro = false;
        await _vm.ScanAsync();
    }

    // ---------- Tweaks ----------

    private bool _offeredRestorePoint;

    /// <summary>Once, before the first change this app makes: offer a System Restore point. False means the user cancelled.</summary>
    private async Task<bool> OfferRestorePointAsync()
    {
        if (_offeredRestorePoint || _vm.HasActiveChanges) return true;
        var answer = MessageBox.Show(this,
            "Create a System Restore point before your first change?\n\nIt needs one administrator prompt. " +
            "Every change is also saved in the change log, so you can undo it there either way.",
            "Restore point", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes && !await _vm.CreateRestorePointAsync()
            && MessageBox.Show(this, "No restore point was made.\n\nMake the change anyway? You can still undo it from the change log.",
                "Restore point", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return false;
        _offeredRestorePoint = true;
        return true;
    }

    private async void OnToggleTweak(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TweakRowVm row } || !_vm.IsIdle) return;
        if (row.NeedsRestartAsAdmin) RestartAsAdmin();
        else if (row.TwoWay)
        {
            var on = !row.IsOn;
            var sides = row.Row.Definition.SideEffects;
            var heads = on && sides is { Count: > 0 } ? "Heads up:\n  • " + string.Join("\n  • ", sides) + "\n\n" : "";
            var ask = MessageBox.Show(this, $"Switch {(on ? "on" : "off")}: {row.Title}?\n\n{row.Description}\n\n{heads}" +
                "Your current value is saved first, and you can undo it on the Changes page.",
                "Apply this change?", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (ask != MessageBoxResult.OK || !await OfferRestorePointAsync()) { _vm.RefreshTweaks(); return; }
            await _vm.SetAsync(row, on);
        }
        else if (row.IsOn && row.Row.Change is { } change) await _vm.UndoAsync(change);
        else
        {
            var d = row.Row.Definition;
            var effects = d.SideEffects is { Count: > 0 } ? "\n\nHeads up:\n  • " + string.Join("\n  • ", d.SideEffects) : "";
            var text = $"{d.Title}{(row.TargetLabel.Length > 0 ? $" ({row.TargetLabel})" : "")}\n\nWhat it changes: {d.Apply}\nWhere: {d.Where}\n\n{d.Description}{effects}\n\n" +
                       "Your current value is saved first, the change is checked after, and you can undo it on the Changes page.";
            var ask = MessageBox.Show(this, text, "Apply this change?", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
            if (ask != MessageBoxResult.OK || !await OfferRestorePointAsync()) { _vm.RefreshTweaks(); return; }
            await _vm.ApplyAsync(row);
        }
    }

    private void RestartAsAdmin()
    {
        var ask = MessageBox.Show(this, "Windows only lets administrators read and change boot settings.\n\n" +
            "Restart Port of Tweaks Util as administrator? Then click this switch again.",
            "Administrator needed", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (ask != MessageBoxResult.OK) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
        }
        catch (System.ComponentModel.Win32Exception) { return; } // the administrator prompt was declined
        Application.Current.Shutdown();
    }

    private async void OnUndoChange(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ChangeVm c } && _vm.IsIdle) await _vm.UndoAsync(c.Record);
    }

    private async void OnUndoAll(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle) return;
        var count = _vm.ChangeItems.Count(c => c.CanUndo);
        var answer = MessageBox.Show(this,
            $"Undo all {count} active change{(count == 1 ? "" : "s")}? Each setting goes back to the value it had before this app changed it.",
            "Undo all changes", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK) await _vm.UndoAllAsync();
    }

    private async void OnUndoIncomplete(object sender, RoutedEventArgs e)
    {
        if (_vm.IsIdle) await _vm.UndoIncompleteAsync();
    }

    private void OnCloseActivity(object sender, RoutedEventArgs e) => _vm.ShowActivity = false;

    /// <summary>Batch apply is only allowed after the user has reviewed the list (spec rule 5).</summary>
    private async void OnApplyAll(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsIdle) return;
        var rows = _vm.TweakRows.Where(r => r.Row.State == Tweaker.Core.Tweaks.RowState.Recommended).ToList();
        if (rows.Count == 0) return;
        var list = string.Join("\n", rows.Select(r => $"  • {r.Title}{(r.TargetLabel.Length > 0 ? $" ({r.TargetLabel})" : "")}{(r.NeedsAdmin ? "  [admin]" : "")}"));
        var preview = MessageBox.Show(this,
            "These changes will be applied one at a time. Each one saves your original value first, is checked after, " +
            $"and can be undone on the Changes page:\n\n{list}\n\nApply them?",
            "Review before applying", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (preview != MessageBoxResult.OK) return;
        var rp = MessageBox.Show(this,
            "Also create a System Restore point first?\n\nIt needs one administrator prompt. Windows only allows one every 24 hours; " +
            "if it skips, the app tells you and carries on, since every change is in the change log anyway.",
            "System Restore point", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (rp == MessageBoxResult.Cancel) return;
        await _vm.ApplyAllAsync(rows, rp == MessageBoxResult.Yes);
    }

    /// <summary>Opens a Windows Settings page or Control Panel applet from a fixed list in the XAML.</summary>
    // ---------- Install apps ----------

    private void OnSelectAllApps(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { Tag: string category }) _vm.SelectAllIn(category);
    }

    private void OnClearApps(object sender, RoutedEventArgs e) => _vm.ClearAppSelection();

    private async void OnInstallSelected(object sender, RoutedEventArgs e)
    {
        var apps = _vm.SelectedToInstall;
        if (apps.Count == 0)
        {
            MessageBox.Show(this, "Tick the apps you want to install first.", "Install apps", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_vm.IsIdle && ConfirmInstall(apps)) await _vm.InstallAppsAsync(apps);
    }

    private async void OnUninstallSelected(object sender, RoutedEventArgs e)
    {
        var apps = _vm.SelectedToUninstall;
        if (apps.Count == 0 || !_vm.IsIdle) return;
        var list = string.Join("\n", apps.Select(a => $"  • {a.Name}"));
        var ok = MessageBox.Show(this, $"Uninstall these?\n\n{list}\n\nEach app's own uninstaller runs, and its settings may be removed.",
            "Uninstall apps", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (ok == MessageBoxResult.OK) await _vm.UninstallAppsAsync(apps);
    }

    /// <summary>Installing downloads software and accepts its license, so the user confirms the exact list first.</summary>
    private bool ConfirmInstall(IReadOnlyList<Tweaker.Core.Apps.AppEntry> apps)
    {
        var list = string.Join("\n", apps.Select(a => $"  • {a.Name}  ({a.Id})"));
        return MessageBox.Show(this,
            $"Install these with winget?\n\n{list}\n\nEach is downloaded from its publisher. Installing means you accept each app's license. " +
            "Some installers may ask for admin permission.",
            "Install apps", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    }

    // ---------- Background apps ----------

    private async void OnRefreshRunning(object sender, RoutedEventArgs e) => await _vm.LoadRunningAppsAsync();

    private void OnOpenRunningLocation(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RunningAppVm a } && a.Path.Length > 0) MainViewModel.OpenFileLocation(a.Path);
    }

    private async void OnEndRunningApp(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RunningAppVm a } || !a.CanEnd) return;
        var ok = MessageBox.Show(this,
            $"End {a.Name}{(a.App.Instances > 1 ? $" ({a.App.Instances} processes)" : "")}?\n\n" +
            "Unsaved work in it will be lost. It isn't uninstalled; you can open it again any time.",
            "End task", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (ok == MessageBoxResult.OK) await _vm.EndRunningAppAsync(a);
    }

    private void OnCopySpecs(object sender, RoutedEventArgs e)
    {
        if (_vm.Inventory is null) return;
        Clipboard.SetText(Tweaker.Core.Presentation.InventoryView.SpecsText(_vm.Inventory));
        if (sender is Button b) { b.ToolTip = "Copied"; }
    }

    // ---------- Cleaner ----------

    private async void OnAnalyzeClean(object sender, RoutedEventArgs e) => await _vm.AnalyzeCleanAsync();

    private async void OnClean(object sender, RoutedEventArgs e)
    {
        var rows = _vm.CleanRows.Where(r => r.IsSelected).ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(this, "Tick what you want to clean first.", "Cleaner", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var list = string.Join("\n", rows.Select(r => $"  • {r.Title}  ({r.SizeText})"));
        if (MessageBox.Show(this, $"Delete these permanently?\n\n{list}\n\nThis can't be undone. Files that are in use are skipped.",
                "Cleaner", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.CleanAsync(rows);
    }

    // ---------- Hosts ----------

    private async void OnAddHost(object sender, RoutedEventArgs e) => await _vm.AddHostAsync(ConfirmHostWarning);

    private bool ConfirmHostWarning(string warning) =>
        MessageBox.Show(this, warning + "\n\nChange it anyway? You can undo it from the Changes page.", "Hosts file",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private async void OnAddTelemetryPreset(object sender, RoutedEventArgs e)
    {
        var n = _vm.TelemetryPresetMissing;
        if (n == 0) { _vm.RefreshHosts(); MessageBox.Show(this, "All of the telemetry servers in this list are already blocked.", "Hosts file"); return; }
        var ok = MessageBox.Show(this,
            $"Block {n} Windows diagnostic-data and error-reporting servers (vortex.data.microsoft.com, watson.telemetry.microsoft.com and similar)?\n\n" +
            "This is a community list, not a Microsoft setting. It doesn't touch Windows Update, Defender, SmartScreen or the Store. " +
            "It's one change, so you can undo it from the Changes page.",
            "Block telemetry servers", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
        if (ok == MessageBoxResult.OK) await _vm.AddTelemetryPresetAsync();
    }

    private void OnRefreshHosts(object sender, RoutedEventArgs e) => _vm.RefreshHosts();

    private void OnOpenHostsFolder(object sender, RoutedEventArgs e) => MainViewModel.OpenFileLocation(Tweaker.Core.Hosts.HostsFile.DefaultPath);

    private async void OnToggleHost(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HostsRowVm row } || !_vm.IsIdle) return;
        var warning = row.Enabled ? null : row.Entry.Hosts.Select(Tweaker.Core.Hosts.HostsFile.Warning).FirstOrDefault(w => w is not null);
        if (warning is not null && !ConfirmHostWarning(warning)) { _vm.RefreshHosts(); return; }
        await _vm.SetHostEnabledAsync(row, !row.Enabled);
    }

    private async void OnRemoveHost(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: HostsRowVm row } || !_vm.IsIdle) return;
        if (MessageBox.Show(this, $"Remove {row.Host} ({row.Address}) from the hosts file?\n\nThe whole file is saved first, so you can undo this on the Changes page.",
                "Hosts file", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.RemoveHostAsync(row);
    }

    // ---------- Store apps ----------

    private void OnSelectAllStore(object sender, RoutedEventArgs e) => _vm.SelectAllStore(StoreSelectAll.IsChecked == true);

    private async void OnUninstallStore(object sender, RoutedEventArgs e)
    {
        var rows = _vm.StoreApps.Where(r => r.IsSelected && r.CanRemove).ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(this, "Tick the apps you want to remove first.", "Uninstall Store apps", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var ok = MessageBox.Show(this,
            $"Remove these apps for your account?\n\n{string.Join("\n", rows.Select(r => $"  • {r.Title}"))}\n\n" +
            "Each removal is recorded. Preinstalled apps can usually be brought back with 'Restore removed'. " +
            "Apps you installed yourself may need reinstalling from the Microsoft Store if Windows deletes their files.",
            "Uninstall Store apps", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
        if (ok && _vm.IsIdle)
        {
            StoreSelectAll.IsChecked = false;
            await _vm.UninstallStoreAppsAsync(rows);
        }
    }

    private async void OnRestoreStore(object sender, RoutedEventArgs e)
    {
        if (_vm.RemovedStoreCount == 0)
        {
            MessageBox.Show(this, "Nothing to restore: this app hasn't removed any Store apps.", "Restore removed", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_vm.IsIdle) await _vm.RestoreRemovedStoreAppsAsync();
    }

    // ---------- Startup ----------

    private void OnStartupSource(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s }) _vm.StartupSource = s;
    }

    private void OnStartupStatus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string s }) _vm.StartupStatus = s;
    }

    private async void OnToggleStartup(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StartupRowVm row } && _vm.IsIdle) await _vm.ToggleStartupAsync(row);
    }

    private void OnOpenStartupLocation(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StartupRowVm row }) MainViewModel.OpenFileLocation(row.ExecutablePath);
    }

    private async void OnDeleteStartupOne(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StartupRowVm row } && _vm.IsIdle && ConfirmStartupDelete([row]))
            await _vm.DeleteStartupAsync([row]);
    }

    private async void OnDeleteStartupSelected(object sender, RoutedEventArgs e)
    {
        var rows = _vm.StartupItems.Where(r => r.IsSelected && r.CanChange).ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(this, "Tick the entries you want to delete first.", "Delete startup entries", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_vm.IsIdle && ConfirmStartupDelete(rows)) await _vm.DeleteStartupAsync(rows);
    }

    private bool ConfirmStartupDelete(IReadOnlyList<StartupRowVm> rows) =>
        MessageBox.Show(this,
            $"Delete from startup?\n\n{string.Join("\n", rows.Select(r => $"  • {r.Name}"))}\n\n" +
            "Each entry is backed up first and can be brought back with 'Restore deleted' or from the Changes page. " +
            "If you only want it to stop starting, use its switch instead.",
            "Delete startup entries", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    private async void OnRestoreStartup(object sender, RoutedEventArgs e)
    {
        if (_vm.DeletedStartupCount == 0)
        {
            MessageBox.Show(this, "Nothing to restore: this app hasn't deleted any startup entries.", "Restore deleted", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_vm.IsIdle) await _vm.RestoreDeletedStartupAsync();
    }

    private void OnBackupStartup(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = _vm.BackupStartup();
            MainViewModel.OpenFileLocation(file);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Couldn't save the backup: {ex.Message}", "Backup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSelectAllStartup(object sender, RoutedEventArgs e) => _vm.SelectAllStartup(StartupSelectAll.IsChecked == true);

    // ---------- Options ----------

    private void OnAccentSwatch(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex }) _vm.OptAccent = hex;
    }

    private void OnAccentHexKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) OnAccentHexCommit(sender, e);
    }

    private void OnAccentHexCommit(object sender, RoutedEventArgs e)
    {
        if (ThemeManager.TryParse(AccentHexBox.Text) is null) AccentHexBox.Text = _vm.OptAccent; // invalid: show the current colour again
        else _vm.OptAccent = AccentHexBox.Text;
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e) => _vm.OpenFolder(_vm.LogFolder);

    private void OnOpenChangeLog(object sender, RoutedEventArgs e) => _vm.OpenFolder(_vm.ChangeLogPath);

    private async void OnCreateRestorePoint(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Create a System Restore point now?\n\nWindows will ask for administrator permission. If System Protection is off, Windows can't make one.",
                "Restore point", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await _vm.CreateRestorePointAsync();
    }

    private void OnResetOptions(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Reset the app's options (theme, accent, intro, scan on launch)? Changes made to Windows aren't affected.",
                "Reset options", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            _vm.ResetOptions();
    }

    private void OnOpenSetting(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string target }) return;
        try
        {
            // Only fixed kinds of targets from the built-in catalog: Settings pages, Control Panel applets,
            // Device Manager, File Explorer options, or a registry key.
            if (target.StartsWith("ms-settings:", StringComparison.Ordinal) || target.EndsWith(".cpl", StringComparison.Ordinal) || target is "devmgmt.msc" or "services.msc" or "windowsdefender://threatsettings")
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            else if (target == "control.exe folders")
                Process.Start(new ProcessStartInfo("control.exe", "folders") { UseShellExecute = true })?.Dispose();
            else if (target.StartsWith("regedit:", StringComparison.Ordinal))
            {
                // Registry Editor opens at the key it remembers; set that first (its own preference, nothing else).
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit"))
                    k.SetValue("LastKey", @"Computer\" + target["regedit:".Length..]);
                Process.Start(new ProcessStartInfo("regedit.exe", "-m") { UseShellExecute = true })?.Dispose();
            }
        }
        catch { /* the page may not exist on this Windows version, or the admin prompt was declined */ }
    }

    /// <summary>Opens the GPU vendor's own settings app: NVIDIA Control Panel or NVIDIA App, AMD Software.</summary>
    private void OnOpenGpuPanel(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string vendor }) return;
        var apps = _vm.Inventory?.InstalledApps ?? [];
        string? Family(string name) => apps.FirstOrDefault(a => a.Name == name)?.FamilyName;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        void Shell(string appId) => Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + appId) { UseShellExecute = false })?.Dispose();
        void Exe(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        try
        {
            if (vendor == "nvidia")
            {
                var nvapp = Path.Combine(pf, @"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe");
                if (Family("NVIDIACorp.NVIDIAControlPanel") is { } f) { Shell(f + "!NVIDIACorp.NVIDIAControlPanel"); return; }
                if (File.Exists(nvapp)) { Exe(nvapp); return; }
            }
            else if (vendor == "amd")
            {
                var exe = Path.Combine(pf, @"AMD\CNext\CNext\RadeonSoftware.exe");
                if (Family("AdvancedMicroDevicesInc-2.AMDRadeonSoftware") is { } f) { Shell(f + "!AMDRadeonsoftwareUWP"); return; }
                if (File.Exists(exe)) { Exe(exe); return; }
            }
        }
        catch { /* fall through to the message */ }
        MessageBox.Show(this, vendor == "nvidia"
                ? "NVIDIA Control Panel and NVIDIA App aren't installed. Get NVIDIA App from nvidia.com, or the Control Panel from the Microsoft Store."
                : "AMD Software isn't installed. Install it with the latest driver from amd.com.",
            "GPU settings", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void OnInstallRevo(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Install Revo Uninstaller Free from its publisher with winget?", "Debloat",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) == MessageBoxResult.OK)
            await _vm.InstallRevoAsync();
    }

    private void OnOpenRevo(object sender, RoutedEventArgs e)
    {
        if (!MainViewModel.OpenRevo())
            MessageBox.Show(this, "Revo Uninstaller wasn't found. Install it first.", "Debloat", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void OnInstallCompanion(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id } fe || !_vm.IsIdle) return;
        var name = fe is Button { Content: string c } ? c.Replace("Install ", "") : id;
        if (MessageBox.Show(this, $"Install {name} from its publisher with winget?", "Install",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) == MessageBoxResult.OK)
            await _vm.InstallToolAsync(id, name);
    }

    private async void OnToggleMsi(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DeviceRowVm row } || !_vm.IsIdle) return;
        var warn = !row.MsiOn && !row.DeclaresMsi
            ? "\n\nThis device's driver doesn't declare MSI support. If it doesn't support it, the device can stop working, and for a disk controller Windows may not start (undo from Safe Mode)."
            : "";
        if (MessageBox.Show(this, $"{(row.MsiOn ? "Turn off" : "Turn on")} MSI mode for {row.Name}?{warn}\n\nTakes effect after a restart. You can undo it from Changes.",
                "MSI mode", MessageBoxButton.OKCancel, warn.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.ToggleMsiAsync(row);
        else _ = _vm.LoadDevicesAsync();
    }

    private async void OnDeviceChoice(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DeviceChoiceVm c } && _vm.IsIdle && !c.IsCurrent) await _vm.SetChoiceAsync(c);
    }

    private async void OnToggleDevice(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DeviceRowVm row } || !_vm.IsIdle) return;
        if (MessageBox.Show(this, $"{(row.IsEnabled ? "Turn off" : "Turn on")} {row.Name}?\n\nSame as Device Manager > {(row.IsEnabled ? "Disable" : "Enable")} device. You can undo it from Changes.",
                "Devices", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.ToggleDeviceEnabledAsync(row);
        else _ = _vm.LoadDevicesAsync();
    }

    private static (int Code, string Output) PowerCfgRun(params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("powercfg.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(20_000);
        return (p.ExitCode, o.Trim());
    }

    private void OnImportPowerPlan(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Power plan (*.pow)|*.pow", Title = "Choose a power plan to add" };
        if (dlg.ShowDialog(this) != true) return;
        if (MessageBox.Show(this, $"Add this power plan to Windows?\n\n{dlg.FileName}\n\nIt is added as a new plan with its own ID, so it can't overwrite any plan you have. It is not switched on until you pick it.",
                "Import power plan", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var (code, output) = PowerCfgRun("/import", dlg.FileName);
        var m = System.Text.RegularExpressions.Regex.Match(output, @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
        if (code != 0 || !m.Success)
        {
            MessageBox.Show(this, "Windows couldn't import that file:\n\n" + output + "\n\nNothing was changed.", "Import power plan", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (MessageBox.Show(this, $"Added as plan {m.Value}.\n\nSwitch to it now? You can switch back to Balanced with the button next to Import.",
                "Import power plan", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            var (c2, o2) = PowerCfgRun("/setactive", m.Value);
            MessageBox.Show(this, c2 == 0 ? "The plan is active." : "Windows couldn't activate it:\n\n" + o2, "Import power plan", MessageBoxButton.OK, c2 == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        _vm.RefreshTweaks();
    }

    private void OnBackToBalanced(object sender, RoutedEventArgs e)
    {
        var (code, output) = PowerCfgRun("/setactive", "381b4222-f694-41f0-9685-ff5bb260df2e");
        MessageBox.Show(this, code == 0 ? "Balanced is the active plan again." : "Windows couldn't switch plans:\n\n" + output, "Power plan", MessageBoxButton.OK, code == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        _vm.RefreshTweaks();
    }

    private void OnSaveNip(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "PortOfTweaks-LowLatency.nip", Filter = "NVIDIA Profile Inspector profile (*.nip)|*.nip" };
        if (dlg.ShowDialog(this) != true) return;
        (string Name, string Id, string Value)[] s =
        [
            ("Power management mode", "1057EB71", "1"),
            ("Maximum pre-rendered frames", "007BA09E", "1"),
            ("Shader Cache - Cache Size", "00198FFF", "1"),
            ("Texture filtering - Quality", "00CE2691", "20"),
            ("Threaded optimization", "20C1221E", "1"),
            ("Vertical Sync", "00A879CF", "138413895"),
            ("Variable refresh rate - G-SYNC for windowed mode", "1194F158", "2"),
        ];
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-16\"?>");
        sb.AppendLine("<ArrayOfProfile>");
        sb.AppendLine("  <Profile>");
        sb.AppendLine("    <ProfileName>Base Profile</ProfileName>");
        sb.AppendLine("    <Executeables />");
        sb.AppendLine("    <Settings>");
        foreach (var (name, id, value) in s)
        {
            sb.AppendLine("      <ProfileSetting>");
            sb.AppendLine($"        <SettingNameInfo>{name}</SettingNameInfo>");
            sb.AppendLine($"        <SettingID>{Convert.ToUInt32(id, 16)}</SettingID>");
            sb.AppendLine($"        <SettingValue>{value}</SettingValue>");
            sb.AppendLine("        <ValueType>Dword</ValueType>");
            sb.AppendLine("      </ProfileSetting>");
        }
        sb.AppendLine("    </Settings>");
        sb.AppendLine("  </Profile>");
        sb.AppendLine("</ArrayOfProfile>");
        System.IO.File.WriteAllText(dlg.FileName, sb.ToString(), System.Text.Encoding.Unicode);
        MessageBox.Show(this, "Saved. In NVIDIA Profile Inspector choose Import (the profile icon), pick this file, then Apply changes. It sets the Base Profile (all games): power mode max performance, 1 pre-rendered frame, shader cache on, texture filtering high performance, threaded optimization on, V-Sync forced off, G-SYNC in windowed mode. The same settings are also available as switches on the GPU tab, with undo.",
            "Profile saved", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void OnGpuTool(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        var name = id == MainViewModel.DduId ? "Display Driver Uninstaller (DDU)" : "NVIDIA Profile Inspector";
        if (MainViewModel.OpenTool(id)) return;
        if (MessageBox.Show(this, $"{name} isn't installed. Install it from its publisher with winget?", "GPU tools",
                MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) == MessageBoxResult.OK && _vm.IsIdle)
            await _vm.InstallToolAsync(id, name);
    }

    private async void OnNetChoice(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NetChoiceVm c } || c.IsCurrent || !_vm.IsIdle) return;
        if (MessageBox.Show(this, $"Set {c.Property.Name} to {c.Label} on {c.Property.Adapter.Adapter.Alias}?\n\nThe adapter reconnects for a few seconds. You can undo it from Changes.",
                "Network adapter", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.OK) == MessageBoxResult.OK)
            await _vm.SetNetOptionAsync(c);
    }

    private async void OnDnsChoice(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DnsChoiceVm c } && !c.IsCurrent && _vm.IsIdle)
            await _vm.SetDnsAsync(c.Adapter, c.Value, c.Label);
    }

    private async void OnDnsCustom(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NetAdapterVm a } || !_vm.IsIdle) return;
        if (Tweaker.Core.Tweaks.NetIds.NormalizeDns(a.CustomDns) is not { } v || v == "auto")
        {
            MessageBox.Show(this, "Enter one or two IPv4 addresses, like 1.1.1.1, 1.0.0.1.", "DNS", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await _vm.SetDnsAsync(a, v, v.Replace(",", ", "));
    }

    private async void OnToggleOtherDevice(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OtherDeviceVm row } || !_vm.IsIdle) return;
        var note = row.HasNote ? "\n\n" + row.Note : "";
        if (MessageBox.Show(this, $"{(row.IsEnabled ? "Turn off" : "Turn on")} {row.Name}?{note}\n\nSame as Device Manager > {(row.IsEnabled ? "Disable" : "Enable")} device. You can undo it from Changes.",
                "Devices", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.ToggleOtherDeviceAsync(row);
        else _ = _vm.LoadOtherDevicesAsync();
    }

    private async void OnStaticIp(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: NetAdapterVm a } || !_vm.IsIdle) return;
        var (value, problem) = Tweaker.Core.Tweaks.NetIds.NormalizeStaticIp(a.IpAddress, a.IpMask, a.IpGateway);
        if (value is null)
        {
            MessageBox.Show(this, problem, "Static IP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var p = value.Split('/');
        if (MessageBox.Show(this,
                $"Give {a.Adapter.Alias} the fixed address {p[0]}/{p[1]} with gateway {p[2]}?\n\n" +
                "Pick an address outside your router's DHCP range so no other device gets it. The connection drops for a few seconds. " +
                (a.Adapter.DnsIsAutomatic ? "Your DNS servers are also pinned, because Windows stops getting them from the router when DHCP is off. " : "") +
                "You can undo it from Changes, or click Automatic (DHCP).",
                "Static IP", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            await _vm.SetStaticIpAsync(a, value);
    }

    private async void OnDhcp(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: NetAdapterVm a } && _vm.IsIdle) await _vm.SetDhcpAsync(a);
    }

    private void OnTweakTab(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tab }) _vm.TweakTab = tab;
    }

    private void OnTweakFilter(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string f }) _vm.TweakFilter = f;
    }

    /// <summary>Jumps to another page by ticking its sidebar item, so the sidebar stays in sync.</summary>
    private void OnGoToPage(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string page }) return;
        foreach (var rb in FindVisualChildren<RadioButton>(this).Where(r => r.GroupName == "Nav" && Equals(r.Tag, page)))
            rb.IsChecked = true;
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in FindVisualChildren<T>(c)) yield return x;
        }
    }

    private void OnDeviceTab(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tab }) _vm.DeviceTab = tab;
    }

    private void OnRisk(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string t } && int.TryParse(t, out var level)) _vm.RiskTolerance = level;
    }

    // ---------- Navigation ----------

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string page } && _vm is not null)
        {
            if (page == "Repair") { _vm.Page = "Tweaks"; _vm.TweakTab = "Repair"; }
            else
            {
                _vm.Page = page;
                if (page == "Tweaks" && _vm.TweakTab == "Repair") _vm.TweakTab = "Windows";
            }
            PageScroll?.ScrollToTop();
            if (page == "Apps") _ = _vm.LoadAppsAsync();
            if (page == "Background") _ = _vm.LoadRunningAppsAsync();
        }
    }

    private async void OnScan(object sender, RoutedEventArgs e) => await _vm.ScanAsync();

    /// <summary>Only http(s) vendor links, opened in the user's browser when they click them.</summary>
    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri is { IsAbsoluteUri: true } uri && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        e.Handled = true;
    }

    // ---------- Reports ----------

    private void OnSaveHtml(object sender, RoutedEventArgs e) =>
        Save("HTML report|*.html", "html", () => HtmlReport.FromMarkdown(MarkdownReport.Render(_vm.Inventory!, _vm.Health!, _vm.ChangeLog)), openAfter: true);

    private void OnSaveMarkdown(object sender, RoutedEventArgs e) =>
        Save("Markdown|*.md", "md", () => MarkdownReport.Render(_vm.Inventory!, _vm.Health!, _vm.ChangeLog), openAfter: false);

    private void OnSaveJson(object sender, RoutedEventArgs e) =>
        Save("JSON|*.json", "json", () => Json.Report(_vm.Inventory!, _vm.Health!), openAfter: false);

    private void Save(string filter, string ext, Func<string> render, bool openAfter)
    {
        if (_vm.Inventory is null || _vm.Health is null)
        {
            SaveStatus.Text = "Run a scan first.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = filter,
            DefaultExt = ext,
            InitialDirectory = AppPaths.ReportFolder(),
            FileName = $"PoTU-report-{_vm.Inventory.CollectedAt:yyyy-MM-dd_HHmm}.{ext}",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, render(), new UTF8Encoding(false));
            SaveStatus.Text = $"Saved to {dialog.FileName}";
            if (openAfter)
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            SaveStatus.Text = $"Couldn't save: {ex.Message}";
        }
    }

    private void OnOpenReports(object sender, RoutedEventArgs e)
    {
        var dir = AppPaths.ReportFolder();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = false })?.Dispose();
    }

    // ---------- Window chrome ----------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Dark title bar to match the app. Purely cosmetic; ignored on builds that don't support it.</summary>
    private void UseDarkTitleBar()
    {
        try
        {
            const int DwmwaUseImmersiveDarkMode = 20;
            var on = ThemeManager.IsDark ? 1 : 0; // title bar follows the app's dark/light mode
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
        }
        catch
        {
            // cosmetic only
        }
    }
}
