using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Selección de UN objeto directamente en los tableros (borde verde pulsante, como el resto de objetivos). Se apoya en el
/// TargetingManager: los objetos candidatos reciben un WorldTargetable temporal de tipo Item. Clic derecho / Esc = no elegir ninguno.
/// </summary>
public static class ItemBoardPicker
{
    private static readonly List<WorldTargetable> _added = new List<WorldTargetable>();
    private static readonly List<TreasureSlot> _shopSlots = new List<TreasureSlot>();
    // Dead Weight: cartas de monstruo elegibles junto con los objetos (su WorldTargetable pasa a tipo Item mientras dura la selección)
    private static readonly List<KeyValuePair<WorldTargetable, TargetType>> _monsterTargets = new List<KeyValuePair<WorldTargetable, TargetType>>();
    private static Action<int> _callback;

    public static bool IsActive => _callback != null;

    /// <summary>Resalta los objetos 'options' en sus tableros. onPick recibe el índice elegido, o -1 si se cancela. Devuelve false si no se pudo abrir.</summary>
    /// <param name="shopSlots">Opcional (The Devil): slots de la tienda también elegibles; su índice de respuesta va después de 'options'.</param>
    /// <param name="monsterSlots">Opcional (Dead Weight): espacios de monstruo (índice de GetAllSlots) también elegibles; su índice va después de la tienda.</param>
    public static bool Begin(List<KeyValuePair<PlayerData, CardData>> options, string prompt, Action<int> onPick, List<int> shopSlots = null, bool canCancel = true, List<int> monsterSlots = null)
    {
        CancelIfActive();
        if (options == null || TargetingManager.Instance == null || UIRegistry.Instance == null) return false;
        int shopCount = shopSlots != null ? shopSlots.Count : 0;
        if (monsterSlots != null && MonsterSlotManager.Instance != null)
        {
            var all = MonsterSlotManager.Instance.GetAllSlots();
            for (int j = 0; j < monsterSlots.Count; j++)
            {
                int si = monsterSlots[j];
                if (si < 0 || si >= all.Count || all[si] == null || !all[si].HasMonster()) continue;
                var top = all[si].GetTopCardObject();
                if (top == null) continue;
                var mwt = top.GetComponentInChildren<WorldTargetable>(true);
                if (mwt == null) continue;
                _monsterTargets.Add(new KeyValuePair<WorldTargetable, TargetType>(mwt, mwt.targetType));
                mwt.targetType = TargetType.Item;
                mwt.pickIndex = options.Count + shopCount + j;
                _added.Add(mwt);
            }
        }
        if (shopSlots != null && TreasureShopManager.Instance != null)
        {
            for (int j = 0; j < shopSlots.Count; j++)
            {
                var slot = TreasureShopManager.Instance.GetSlot(shopSlots[j]);
                if (slot == null || !slot.HasTreasure()) continue;
                var swt = slot.GetComponent<WorldTargetable>();
                if (swt == null) swt = slot.gameObject.AddComponent<WorldTargetable>();
                swt.targetType = TargetType.Item;
                // El slot tiene varios sprites (marco, precio...): el objetivo es la carta. Antes el collider se ajustaba al primer
                // sprite hijo que encontraba y la carta de la tienda no se podía clicar (The Devil)
                if (slot.treasureRenderer != null && slot.treasureRenderer.sprite != null) swt.UseRenderer(slot.treasureRenderer);
                swt.pickIndex = options.Count + j;
                swt.enableHoverEffect = false;
                _added.Add(swt);
                _shopSlots.Add(slot);
            }
        }
        AttachToBoards(options, false);
        if (_added.Count == 0) { Cleanup(); return false; }
        _options = options;
        _callback = onPick;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Item }, prompt, sel => Finish(sel != null ? sel.targetIndex : -1));
        TargetingManager.Instance.allowCancel = canCancel; // elección obligatoria (robo de The Devil): el clic derecho no la salta
        return true;
    }

    private static List<KeyValuePair<PlayerData, CardData>> _options;

    /// <summary>Marca como elegibles las cartas de 'options' en los tableros (las que aún no lo estén).</summary>
    private static void AttachToBoards(List<KeyValuePair<PlayerData, CardData>> options, bool highlightNow)
    {
        for (int i = 0; i < options.Count; i++)
        {
            var owner = options[i].Key; var card = options[i].Value;
            if (owner == null || card == null || UIRegistry.Instance == null) continue;
            if (!UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out var board) || board == null) continue;
            PlayerItemPreview found = null;
            foreach (var pv in board.GetComponentsInChildren<PlayerItemPreview>(true))
                if (pv != null && ReferenceEquals(pv.Card, card)) { found = pv; break; }
            if (found == null) continue;
            var wt = found.GetComponent<WorldTargetable>();
            if (wt != null && _added.Contains(wt)) continue;
            if (wt == null) wt = found.gameObject.AddComponent<WorldTargetable>();
            wt.targetType = TargetType.Item;
            wt.pickIndex = i;
            wt.enableHoverEffect = false;
            _added.Add(wt);
            if (highlightNow) { wt.Highlight(true); wt.SetInteractable(true); }
        }
    }

    /// <summary>
    /// El tablero de un jugador se redibujó (RefreshItems destruye y recrea las cartas) en plena selección: las cartas nuevas
    /// no tenían la marca de elegibles y no se podía elegir nada (Contract from Below). Se vuelven a marcar.
    /// </summary>
    public static void ReapplyIfActive()
    {
        if (_callback == null || _options == null) return;
        _added.RemoveAll(w => w == null);
        AttachToBoards(_options, true);
    }

    private static void HandleUserCanceled() { Finish(-1); }

    private static void Finish(int index)
    {
        var cb = _callback;
        Cleanup();
        cb?.Invoke(index);
    }

    /// <summary>Cierra la selección sin avisar (el servidor ya cerró la consulta: tiempo agotado o respuesta recibida).</summary>
    public static void CancelIfActive()
    {
        if (_callback == null) return;
        Cleanup();
        if (TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting) TargetingManager.Instance.CancelTargeting();
    }

    private static void Cleanup()
    {
        TargetingManager.OnTargetingUserCanceled -= HandleUserCanceled;
        if (TargetingManager.Instance != null) TargetingManager.Instance.allowCancel = true;
        _callback = null;
        _options = null;
        foreach (var wt in _added)
        {
            if (wt == null) continue;
            wt.Highlight(false);
            int mi = _monsterTargets.FindIndex(kv => kv.Key == wt);
            if (mi >= 0) { wt.targetType = _monsterTargets[mi].Value; wt.pickIndex = -1; continue; } // carta de monstruo: se queda con su objetivo original
            UnityEngine.Object.Destroy(wt);
        }
        _added.Clear();
        _monsterTargets.Clear();
        foreach (var s in _shopSlots) if (s != null) s.RefitVisual(); // el WorldTargetable temporal reajustó su collider
        _shopSlots.Clear();
    }
}
