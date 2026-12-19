using System;
using UnityEngine;

/// <summary>
/// Selección de UN monstruo directamente en el tablero (borde verde pulsante), apoyada en el TargetingManager.
/// onPick recibe el índice del espacio de monstruo (MonsterSlotManager.GetAllSlots); -1 si se cancela (clic derecho / Esc).
/// </summary>
public static class MonsterBoardPicker
{
    private static Action<int> _callback;
    private static bool[] _enabled;

    public static bool IsActive => _callback != null;

    /// <param name="enabled">Qué espacios se pueden elegir (por índice); los demás no resaltan. null = todos.</param>
    public static bool Begin(string prompt, Action<int> onPick, bool[] enabled = null)
    {
        CancelIfActive();
        if (TargetingManager.Instance == null || MonsterSlotManager.Instance == null) return false;
        _callback = onPick; _enabled = enabled;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        Start(prompt);
        return true;
    }

    private static int SlotIndexOf(WorldTargetable w)
    {
        var slot = w != null ? w.GetComponentInParent<MonsterSlot>() : null;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        return slot != null && all != null ? all.IndexOf(slot) : -1;
    }

    private static bool Allowed(int i) => i >= 0 && (_enabled == null || (i < _enabled.Length && _enabled[i]));

    private static void Start(string prompt)
    {
        TargetingManager.Instance.WorldTargetFilter = w => w == null || w.targetType != TargetType.Monster || Allowed(SlotIndexOf(w));
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Monster }, prompt, sel =>
        {
            int idx = -1;
            var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
            if (sel != null && sel.targetMonsterCard != null && all != null)
                for (int i = 0; i < all.Count; i++)
                    if (all[i] != null && all[i].CurrentMonster == sel.targetMonsterCard) { idx = i; break; }
            if (!Allowed(idx)) { if (_callback != null) Start(prompt); return; } // espacio no válido: se sigue eligiendo
            Finish(idx);
        });
    }

    private static void HandleUserCanceled() { Finish(-1); }

    private static void Finish(int index)
    {
        var cb = _callback;
        Cleanup();
        cb?.Invoke(index);
    }

    public static void CancelIfActive()
    {
        if (_callback == null) return;
        Cleanup();
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) TargetingManager.Instance.CancelTargeting();
    }

    private static void Cleanup()
    {
        TargetingManager.OnTargetingUserCanceled -= HandleUserCanceled;
        _callback = null; _enabled = null;
    }
}
