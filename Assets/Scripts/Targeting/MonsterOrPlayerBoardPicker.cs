using System;
using UnityEngine;

/// <summary>
/// Selección de UN monstruo o UN jugador directamente en el tablero (borde verde pulsante en los elegibles), apoyada en el TargetingManager.
/// onPick recibe el índice del espacio de monstruo (0..15) o 16 + playerId para un jugador; -1 si se cancela (clic derecho / Esc).
/// </summary>
public static class MonsterOrPlayerBoardPicker
{
    private static Action<int> _callback;
    private static bool[] _enabled;
    private static string _prompt;

    public static bool IsActive => _callback != null;

    /// <param name="enabled">Qué índices se pueden elegir (0..15 espacios, 16+ jugadores). null = todos.</param>
    public static bool Begin(string prompt, Action<int> onPick, bool[] enabled = null)
    {
        CancelIfActive();
        if (TargetingManager.Instance == null) return false;
        _callback = onPick; _enabled = enabled; _prompt = prompt;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        Start();
        return true;
    }

    private static int SlotIndexOf(WorldTargetable w)
    {
        var slot = w != null ? w.GetComponentInParent<MonsterSlot>() : null;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        return slot != null && all != null ? all.IndexOf(slot) : -1;
    }

    private static bool Allowed(int i) => i >= 0 && (_enabled == null || (i < _enabled.Length && _enabled[i]));

    private static void Start()
    {
        TargetingManager.Instance.WorldTargetFilter = w =>
        {
            if (w == null) return true;
            if (w.targetType == TargetType.Monster) return Allowed(SlotIndexOf(w));
            if (w.targetType == TargetType.Player) return Allowed(16 + w.playerIndex);
            return true;
        };
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Monster, TargetType.Player }, _prompt, sel =>
        {
            int idx = -1;
            if (sel != null && sel.targetType == TargetType.Player && sel.targetPlayer != null) idx = 16 + sel.targetPlayer.playerId;
            else if (sel != null && sel.targetMonsterCard != null && MonsterSlotManager.Instance != null)
            {
                var all = MonsterSlotManager.Instance.GetAllSlots();
                for (int i = 0; all != null && i < all.Count; i++)
                    if (all[i] != null && all[i].CurrentMonster == sel.targetMonsterCard) { idx = i; break; }
            }
            if (!Allowed(idx)) { if (_callback != null) Start(); return; } // objetivo no válido: se sigue eligiendo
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
