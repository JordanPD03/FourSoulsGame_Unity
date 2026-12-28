using System;
using UnityEngine;

/// <summary>
/// Selección en el tablero de UN monstruo o del mazo de monstruos (borde verde pulsante en los elegibles), p.ej. Mom's Eye Shadow.
/// onPick recibe el índice del espacio de monstruo, 'enabled.Length - 1' si se eligió el mazo de monstruos, o -1 si se cancela.
/// </summary>
public static class MonsterOrDeckBoardPicker
{
    private static Action<int> _callback;
    private static bool[] _enabled; // por espacio; el último elemento = el mazo de monstruos

    public static bool IsActive => _callback != null;

    public static bool Begin(string prompt, Action<int> onPick, bool[] enabled)
    {
        CancelIfActive();
        if (TargetingManager.Instance == null || MonsterSlotManager.Instance == null || enabled == null || enabled.Length < 2) return false;
        _callback = onPick; _enabled = enabled;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        Start(prompt);
        return true;
    }

    private static int DeckIndex => _enabled != null ? _enabled.Length - 1 : -1;

    private static int SlotIndexOf(WorldTargetable w)
    {
        var slot = w != null ? w.GetComponentInParent<MonsterSlot>() : null;
        var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
        return slot != null && all != null ? all.IndexOf(slot) : -1;
    }

    private static bool Allowed(int i) => _enabled != null && i >= 0 && i < _enabled.Length && _enabled[i];

    private static void Start(string prompt)
    {
        TargetingManager.Instance.WorldTargetFilter = w =>
        {
            if (w == null) return true;
            if (w.targetType == TargetType.Monster) { int i = SlotIndexOf(w); return i < DeckIndex && Allowed(i); }
            if (w.targetType == TargetType.Deck) return w.deckType == DeckType.Monster && Allowed(DeckIndex);
            return true;
        };
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Monster, TargetType.Deck }, prompt, sel =>
        {
            int idx = -1;
            if (sel != null && sel.targetType == TargetType.Deck)
            {
                if (sel.targetDeck == DeckType.Monster) idx = DeckIndex;
            }
            else if (sel != null && sel.targetMonsterCard != null)
            {
                var all = MonsterSlotManager.Instance != null ? MonsterSlotManager.Instance.GetAllSlots() : null;
                if (all != null)
                    for (int i = 0; i < all.Count && i < DeckIndex; i++)
                        if (all[i] != null && all[i].CurrentMonster == sel.targetMonsterCard) { idx = i; break; }
            }
            if (!Allowed(idx)) { if (_callback != null) Start(prompt); return; } // no válido: se sigue eligiendo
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
