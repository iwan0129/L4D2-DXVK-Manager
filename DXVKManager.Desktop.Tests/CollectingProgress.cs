using DXVKManager.Core.Game;

namespace DXVKManager.Desktop.Tests;

/// <summary>
/// A synchronous <see cref="IProgress{T}"/> sink. <see cref="Progress{T}"/> posts its callback to
/// the current synchronization context (or the thread pool when there is none), which makes any
/// assertion taken right after the call racy; tests collect through this instead.
/// </summary>
internal sealed class CollectingProgress : IProgress<PatchProgress>
{
    private readonly List<PatchProgress> received;

    public CollectingProgress(List<PatchProgress> received) => this.received = received;

    public void Report(PatchProgress value) => received.Add(value);
}