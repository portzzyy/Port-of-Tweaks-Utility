namespace Tweaker.Core.Model;

/// <summary>Ordered most-severe first. Stop means "do not tune this machine at all yet".</summary>
public enum Severity { Stop = 0, Critical = 1, Warning = 2, Info = 3 }

public sealed record Finding(
    string Id,
    Severity Severity,
    string Title,
    string Detail,
    string? Action = null,
    bool BlocksTuning = false,
    IReadOnlyList<string>? Links = null);

public sealed record HealthReport(IReadOnlyList<Finding> Findings)
{
    /// <summary>True when crashes, WHEA errors or a failing drive mean tuning must wait.</summary>
    public bool StabilityGate => Findings.Any(f => f.BlocksTuning);

    public IEnumerable<Finding> Ordered => Findings.OrderBy(f => f.Severity).ThenBy(f => f.Id, StringComparer.Ordinal);
}
