using DXVKManager.Core.Game;

namespace DXVKManager.Desktop.Services;

/// <summary>
/// Decides which DXVK variant the "DXVK build" dropdown shows after a refresh.
/// </summary>
public static class DXVKVariantSelection
{
    /// <summary>
    /// Picks the variant to display. With a wrapper installed the choice comes from the variant the
    /// install recorded, so the dropdown never shows a stale selection; without one it falls back to
    /// the persisted setting.
    /// </summary>
    /// <param name="state">What the game folder currently holds.</param>
    /// <param name="persistedVariantId">The variant the user last chose.</param>
    /// <param name="seededVariantId">The variant an earlier refresh seeded, or null when none was.</param>
    public static Selection Select(DXVKState state, string persistedVariantId, string? seededVariantId)
    {
        string persisted = DXVKVariant.FromId(persistedVariantId).Id;
        if (!state.Installed)
        {
            return new Selection(persisted, Seeded: null);
        }

        string installed = DXVKVariant.FromId(state.InstalledVariant).Id;
        bool reseed = !string.Equals(seededVariantId, installed, StringComparison.OrdinalIgnoreCase);
        return reseed
            ? new Selection(installed, installed)
            : new Selection(persisted, Seeded: null);
    }

    /// <param name="VariantId">The variant the dropdown should show.</param>
    /// <param name="Seeded">
    /// The variant just taken from the game folder, or null when the selection was left alone.
    /// </param>
    public readonly record struct Selection(string VariantId, string? Seeded);
}