namespace DXVKManager.Core.Game;

/// <summary>
/// Progress for a staged-tree build or an in-place patch run. <see cref="Total"/> is 0 when the
/// caller has not enumerated the work yet.
/// </summary>
public sealed record PatchProgress(int Completed, int Total, string Current, string Phase)
{
    /// <summary>
    /// Optional human-readable detail shown instead of the raw "completed / total" counters, used
    /// when the units are not plain items (for example bytes during a download).
    /// </summary>
    public string? Label { get; init; }
};