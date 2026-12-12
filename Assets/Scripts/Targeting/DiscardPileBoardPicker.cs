using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Selección de UNA pila de descarte directamente en el tablero: solo las habilitadas (p. ej. con cartas) muestran un borde verde
/// pulsante y se pueden clicar. Índices: 0 = Loot, 1 = Tesoros, 2 = Monstruos, 3 = Habitaciones.
/// onPick recibe el índice, o -1 si se cancela (clic derecho / Esc).
/// </summary>
public static class DiscardPileBoardPicker
{
    private static readonly List<DiscardPileUI> _piles = new List<DiscardPileUI>();
    private static Action<int> _callback;
    private static readonly CardType[] Types = { CardType.Loot, CardType.Treasure, CardType.Monster, CardType.Room };

    public static bool IsActive => _callback != null;

    public static bool Begin(bool[] enabled, string prompt, Action<int> onPick)
    {
        CancelIfActive();
        if (enabled == null || UIRegistry.Instance == null || TargetingManager.Instance == null) return false;
        for (int i = 0; i < Types.Length && i < enabled.Length; i++)
        {
            if (!enabled[i]) continue;
            var pile = FindPile(Types[i]);
            if (pile == null) continue;
            pile.SetPickable(true);
            _piles.Add(pile);
        }
        if (_piles.Count == 0) return false;
        _callback = onPick;
        DiscardPileUI.PickHandler = type => Finish(IndexOf(type));
        DiscardPileUI.PickCancel = () => Finish(-1);
        // El TargetingManager aporta el fondo oscuro y el mensaje, igual que el resto de selecciones (ningún objetivo propio: la pila recibe el clic).
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.DiscardPile }, prompt, sel => { });
        return true;
    }

    /// <summary>Registro primero; si la pila no está registrada (orden de inicialización) se busca en la escena y se registra.</summary>
    private static DiscardPileUI FindPile(CardType type)
    {
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetDiscardPile(type, out var reg) && reg != null) return reg;
        foreach (var p in UnityEngine.Object.FindObjectsByType<DiscardPileUI>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (p != null && p.isDiscardPile && p.pileType == type)
            {
                if (UIRegistry.Instance != null) UIRegistry.Instance.RegisterDiscardPile(type, p);
                return p;
            }
        return null;
    }

    private static void HandleUserCanceled() { Finish(-1); }

    private static int IndexOf(CardType t) { for (int i = 0; i < Types.Length; i++) if (Types[i] == t) return i; return -1; }

    private static void Finish(int index)
    {
        var cb = _callback;
        if (cb == null) return;
        Cleanup();
        cb(index);
    }

    /// <summary>Cierra la selección sin avisar (el servidor ya cerró la consulta).</summary>
    public static void CancelIfActive()
    {
        if (_callback == null && _piles.Count == 0) return;
        Cleanup();
    }

    private static void Cleanup()
    {
        TargetingManager.OnTargetingUserCanceled -= HandleUserCanceled;
        _callback = null;
        DiscardPileUI.PickHandler = null;
        DiscardPileUI.PickCancel = null;
        foreach (var p in _piles) if (p != null) p.SetPickable(false);
        _piles.Clear();
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) TargetingManager.Instance.CancelTargeting();
    }
}
