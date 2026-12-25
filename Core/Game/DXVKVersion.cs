namespace DXVKManager.Core.Game;

/// <summary>
/// Compares dotted DXVK version strings numerically, component by component, so an installed
/// wrapper is never downgraded by a newer install.
/// </summary>
internal static class DXVKVersion
{
    /// <summary>Parses a version such as <c>3.2.1</c>. Missing components compare as zero.</summary>
    internal static bool TryParse(string? text, out int[] parts)
    {
        parts = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] fields = text!.Trim().Split('.');
        int[] parsed = new int[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            if (!int.TryParse(fields[i], out int value) || value < 0)
            {
                parts = [];
                return false;
            }

            parsed[i] = value;
        }

        parts = parsed;
        return true;
    }

    /// <summary>Negative when <paramref name="left"/> is older than <paramref name="right"/>.</summary>
    internal static int Compare(string? left, string? right)
    {
        bool leftOk = TryParse(left, out int[] leftParts);
        bool rightOk = TryParse(right, out int[] rightParts);
        if (!leftOk && !rightOk)
        {
            return 0;
        }

        // An unparsable version (for example a hand-written marker) is treated as the oldest.
        if (!leftOk)
        {
            return -1;
        }

        if (!rightOk)
        {
            return 1;
        }

        int shared = Math.Min(leftParts.Length, rightParts.Length);
        for (int i = 0; i < shared; i++)
        {
            if (leftParts[i] != rightParts[i])
            {
                return leftParts[i].CompareTo(rightParts[i]);
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    /// <summary>True when <paramref name="candidate"/> is newer than <paramref name="installed"/>.</summary>
    internal static bool IsNewer(string? candidate, string? installed) => Compare(candidate, installed) > 0;
}