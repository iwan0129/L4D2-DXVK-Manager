namespace DxvkManager.Core.Pe;

/// <summary>What the patcher found for one target binary before touching it.</summary>
public sealed record PeTargetStatus
{
    public required string Path { get; init; }

    public required bool Exists { get; init; }

    public required bool Is32Bit { get; init; }

    public required bool IsLargeAddressAware { get; init; }

    public required ushort DllCharacteristics { get; init; }

    public required int DllCharacteristicsOffset { get; init; }

    public required long FileSize { get; init; }

    public string? Error { get; init; }

    public bool Patchable => Exists && Error is null && Is32Bit && !IsLargeAddressAware;

    public string ShortState =>
        Error is not null ? "unreadable"
        : !Exists ? "missing"
        : IsLargeAddressAware ? "patched"
        : Is32Bit ? "unpatched"
        : "not 32-bit";
}