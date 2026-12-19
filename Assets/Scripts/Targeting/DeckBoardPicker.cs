using System;
using UnityEngine;

/// <summary>
/// Selección de UN mazo directamente en el tablero (los mazos resaltan con el borde verde pulsante), como Sleight of Hand.
/// onPick recibe 0 = Loot, 1 = Tesoros, 2 = Monstruos, 3 = Habitaciones; -1 si se cancela (clic derecho / Esc).
/// </summary>
public static class DeckBoardPicker
{
    private static Action<int> _callback;

    public static bool IsActive => _callback != null;

    /// <param name="enabled">Opcional: qué mazos se pueden elegir (0 Loot, 1 Tesoros, 2 Monstruos, 3 Habitaciones); los demás no resaltan.</param>
    public static bool Begin(string prompt, Action<int> onPick, bool[] enabled = null)
    {
        CancelIfActive();
        if (TargetingManager.Instance == null) return false;
        _callback = onPick;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        var en = enabled;
        TargetingManager.Instance.WorldTargetFilter = en == null ? null : (Func<WorldTargetable, bool>)(w =>
        {
            if (w == null || w.targetType != TargetType.Deck) return true;
            int i = w.deckType == DeckType.Loot ? 0 : w.deckType == DeckType.Treasure ? 1 : w.deckType == DeckType.Monster ? 2 : w.deckType == DeckType.Room ? 3 : -1;
            return i >= 0 && i < en.Length && en[i];
        });
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Deck }, prompt, sel =>
        {
            int idx = -1;
            if (sel != null)
                switch (sel.targetDeck) { case DeckType.Loot: idx = 0; break; case DeckType.Treasure: idx = 1; break; case DeckType.Monster: idx = 2; break; case DeckType.Room: idx = 3; break; }
            Finish(idx);
        });
        return true;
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
        _callback = null;
    }
}
