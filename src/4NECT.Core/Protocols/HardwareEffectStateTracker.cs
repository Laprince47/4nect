using System.Collections.Concurrent;

namespace FourNect.Core.Protocols;

/// <summary>
/// Thread-safe per-strip tracker for active onboard hardware effects (e.g. MELK Symphony / Scene DIY Flow).
/// Prevents LightEngine frames from fighting a running chip animation on that strip, while allowing
/// instant atomic reset across the whole network whenever the user switches to any synchronized PC mode.
/// </summary>
public sealed class HardwareEffectStateTracker
{
    private readonly ConcurrentDictionary<string, string> _activeHardwareEffects = new(StringComparer.Ordinal);

    public bool HasAnyRunning => !_activeHardwareEffects.IsEmpty;

    public int RunningCount => _activeHardwareEffects.Count;

    public bool IsRunning(string stripId)
        => !string.IsNullOrEmpty(stripId) && _activeHardwareEffects.ContainsKey(stripId);

    public string? GetActiveLabel(string stripId)
        => !string.IsNullOrEmpty(stripId) && _activeHardwareEffects.TryGetValue(stripId, out var label)
            ? label
            : null;

    public void SetRunning(string stripId, string effectLabel = "Аппаратный режим")
    {
        if (string.IsNullOrEmpty(stripId))
            return;
        _activeHardwareEffects[stripId] = string.IsNullOrWhiteSpace(effectLabel) ? "Аппаратный режим" : effectLabel;
    }

    public void SetRunningMany(IEnumerable<string> stripIds, string effectLabel = "Аппаратный режим")
    {
        foreach (string id in stripIds)
            SetRunning(id, effectLabel);
    }

    public bool Clear(string stripId)
        => !string.IsNullOrEmpty(stripId) && _activeHardwareEffects.TryRemove(stripId, out _);

    public int ClearAll()
    {
        int count = _activeHardwareEffects.Count;
        _activeHardwareEffects.Clear();
        return count;
    }
}
