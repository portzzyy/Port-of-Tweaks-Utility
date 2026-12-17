using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Tweaker.Core.Tweaks;

namespace Tweaker.Apply;

/// <summary>
/// Privilege separation: the app runs as a normal user. For a tweak marked requires_admin, it relaunches
/// itself elevated for exactly one write (one UAC prompt), then the normal-user app verifies and logs it.
/// </summary>
public sealed class ProcessElevator(string exePath) : IElevator
{
    public const string Argument = "--elevated-write";
    public const string RestorePointArgument = "--elevated-restore-point";

    public enum RestorePointResult { Created = 0, Skipped = 4, Unavailable = 5, Declined = 6, Failed = 7 }

    /// <summary>Asks for admin once and creates a System Restore point, reporting whether Windows actually made one.</summary>
    public RestorePointResult CreateRestorePoint(string description)
    {
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(description));
        var psi = new ProcessStartInfo(exePath, $"{RestorePointArgument} {payload}")
        {
            UseShellExecute = true,
            Verb = IsProcessElevated() ? "" : "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return RestorePointResult.Failed;
            p.WaitForExit();
            return Enum.IsDefined(typeof(RestorePointResult), p.ExitCode) ? (RestorePointResult)p.ExitCode : RestorePointResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return RestorePointResult.Declined;
        }
    }

    /// <summary>
    /// Runs elevated. Counts restore points before and after, because Windows returns success but silently skips
    /// a new point if one was made in the last 24 hours (default SystemRestorePointCreationFrequency).
    /// </summary>
    public static int RunRestorePoint(string payload, Action<string> log)
    {
        try
        {
            var description = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            if (description.Length > 200) description = description[..200];
            int Count()
            {
                using var searcher = new System.Management.ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber FROM SystemRestore");
                using var results = searcher.Get();
                return results.Count;
            }
            var before = Count();
            using var sr = new System.Management.ManagementClass(@"root\default", "SystemRestore", null);
            using var inParams = sr.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = description;
            inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
            inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
            using var outParams = sr.InvokeMethod("CreateRestorePoint", inParams, null);
            var rc = Convert.ToInt32(outParams["ReturnValue"]);
            if (rc != 0)
            {
                log($"RESTORE POINT failed rc={rc} (System Restore may be off)");
                return (int)RestorePointResult.Unavailable;
            }
            var created = Count() > before;
            log(created ? "RESTORE POINT created" : "RESTORE POINT skipped by Windows (one already made in the last 24 hours)");
            return (int)(created ? RestorePointResult.Created : RestorePointResult.Skipped);
        }
        catch (Exception ex)
        {
            log($"RESTORE POINT error: {ex.Message}");
            return (int)RestorePointResult.Unavailable;
        }
    }

    private sealed record Request(string TweakId, string TargetId, bool Exists, string? Value, Guid ErrorId = default);

    /// <summary>Where the helper leaves its error message. Only a GUID travels in the request, never a path.</summary>
    private static string ErrorFile(Guid id) => Path.Combine(Path.GetTempPath(), $"potu-error-{id:N}.txt");

    private static void ReportError(Guid id, string message)
    {
        if (id == Guid.Empty) return;
        try
        {
            using var f = new FileStream(ErrorFile(id), FileMode.CreateNew, FileAccess.Write); // never overwrites anything
            f.Write(Encoding.UTF8.GetBytes(message));
        }
        catch (IOException) { /* the exit code still reports the failure */ }
    }

    private static string Hash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public bool IsElevated => IsProcessElevated();

    public static bool IsProcessElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public void WriteElevated(TweakDefinition t, TweakTarget target, SettingValue value)
    {
        var errorId = Guid.NewGuid();
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new Request(t.Id, target.Id, value.Exists, value.Value, errorId))));
        // Command lines max out near 32K characters; a big hosts file goes through a request file instead.
        if (payload.Length > 30_000)
        {
            var file = Path.Combine(Path.GetTempPath(), $"potu-request-{Guid.NewGuid():N}.txt");
            File.WriteAllText(file, payload);
            // The helper checks the hash, so the file can't be swapped while the admin prompt is up.
            payload = $"@{file}|{Hash(payload)}";
        }
        try { StartHelper(payload, errorId); }
        finally
        {
            ReadCache.ClearAll();
            if (payload.StartsWith('@') && File.Exists(payload[1..payload.IndexOf('|')])) File.Delete(payload[1..payload.IndexOf('|')]);
        }
    }

    private void StartHelper(string payload, Guid errorId)
    {
        var psi = new ProcessStartInfo(exePath, $"{Argument} \"{payload}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        Process? p;
        try
        {
            p = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC prompt declined
        {
            throw new OperationCanceledException("You declined the administrator prompt, so nothing was changed.");
        }
        using (p)
        {
            if (p is null) throw new InvalidOperationException("Couldn't start the administrator helper.");
            p.WaitForExit();
            if (p.ExitCode == 0) return;
            var file = ErrorFile(errorId);
            if (!File.Exists(file)) throw new InvalidOperationException($"The administrator helper couldn't make the change (code {p.ExitCode}).");
            var why = File.ReadAllText(file);
            File.Delete(file);
            throw new InvalidOperationException(why);
        }
    }

    /// <summary>
    /// Reads "@file|hash" and removes the file. The path comes from the command line and this runs as administrator, so
    /// only a file named the way this app names its requests is touched: otherwise the delete could be aimed anywhere.
    /// </summary>
    public static string TakeRequestFile(string payload)
    {
        var parts = payload[1..].Split('|');
        if (parts.Length != 2 || !IsRequestFileName(Path.GetFileName(parts[0]))) throw new InvalidDataException("Not a request file.");
        var text = File.ReadAllText(parts[0]);
        if (Hash(text) != parts[1]) throw new InvalidDataException("The request file was changed.");
        try { File.Delete(parts[0]); } catch { /* temp file */ }
        return text;
    }

    private static bool IsRequestFileName(string name) =>
        name.Length == "potu-request-".Length + 32 + ".txt".Length
        && name.StartsWith("potu-request-", StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal)
        && name.AsSpan(13, 32).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>
    /// Runs inside the elevated helper process. Only writes catalog entries that are shipped and marked
    /// requires_admin; the key and value name always come from the built-in catalog, never from the caller.
    /// </summary>
    public static int RunElevatedWrite(string payload, Action<string> log)
    {
        var errorId = Guid.Empty;
        try
        {
            if (payload.StartsWith('@'))
            {
                payload = TakeRequestFile(payload);
            }
            var req = JsonSerializer.Deserialize<Request>(Encoding.UTF8.GetString(Convert.FromBase64String(payload)))
                      ?? throw new InvalidDataException("Empty request.");
            errorId = req.ErrorId;
            var catalog = TweakCatalog.LoadEmbedded();
            var t = catalog.Find(req.TweakId);
            var target = new TweakTarget(req.TargetId, "");
            if (t is null || t.Kind != TweakKind.Setting || !ProviderRegistry.Create().TryGetValue(t.Provider, out var provider)
                || !provider.RequiresAdmin(t, target))
            {
                log($"ELEVATED refused: '{req.TweakId}' is not an admin setting in the built-in catalog");
                ReportError(errorId, $"'{req.TweakId}' isn't an administrator setting in this version of the app.");
                return 2;
            }
            var value = req.Exists ? SettingValue.Of(req.Value ?? "") : SettingValue.Absent;
            provider.Write(t, target, value);
            log($"ELEVATED wrote {t.Id} = {value}");
            return 0;
        }
        catch (Exception ex)
        {
            log($"ELEVATED failed: {ex}");
            ReportError(errorId, ex.Message);
            return 3;
        }
    }
}
