using System.Diagnostics;
using System.Management;
using Tweaker.Core.Model;

namespace Tweaker.Probes;

/// <summary>
/// Runs each probe in isolation: a failing probe records why and returns null/empty,
/// and never takes the rest of the inventory down with it.
/// </summary>
public sealed class ProbeContext(Action<string> log)
{
    public List<ProbeResult> Results { get; } = [];

    public T? Run<T>(string name, Func<T?> probe) where T : class
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var value = probe();
            Record(name, value is null ? ProbeStatus.Unavailable : ProbeStatus.Ok, value is null ? "no data returned" : null, sw);
            return value;
        }
        catch (Exception ex)
        {
            var (status, msg) = Classify(ex);
            Record(name, status, msg, sw);
            return null;
        }
    }

    public List<T> RunList<T>(string name, Func<List<T>> probe) => Run(name, () => probe()) ?? [];

    private void Record(string name, ProbeStatus status, string? message, Stopwatch sw)
    {
        var r = new ProbeResult(name, status, message, sw.ElapsedMilliseconds);
        lock (Results) Results.Add(r);
        log($"READ {name}: {status}{(message is null ? "" : " — " + message)} ({r.DurationMs} ms)");
    }

    private static (ProbeStatus, string) Classify(Exception ex) => ex switch
    {
        UnauthorizedAccessException => (ProbeStatus.NeedsAdmin, "access denied"),
        System.Security.SecurityException => (ProbeStatus.NeedsAdmin, "access denied"),
        ManagementException { ErrorCode: ManagementStatus.AccessDenied } => (ProbeStatus.NeedsAdmin, "access denied"),
        ManagementException { ErrorCode: ManagementStatus.InvalidNamespace or ManagementStatus.InvalidClass or ManagementStatus.NotSupported } m
            => (ProbeStatus.Unavailable, m.ErrorCode.ToString()),
        System.Diagnostics.Eventing.Reader.EventLogException e => (ProbeStatus.Error, e.Message),
        _ => (ProbeStatus.Error, $"{ex.GetType().Name}: {ex.Message}"),
    };
}
