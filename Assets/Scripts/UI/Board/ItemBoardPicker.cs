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
    private static Action<int> _callback;

    public static bool IsActive => _callback != null;

    /// <summary>Resalta los objetos 'options' en sus tableros. onPick recibe el índice elegido, o -1 si se cancela. Devuelve false si no se pudo abrir.</summary>
    public static bool Begin(List<KeyValuePair<PlayerData, CardData>> options, string prompt, Action<int> onPick)
    {
        CancelIfActive();
        if (options == null || TargetingManager.Instance == null || UIRegistry.Instance == null) return false;
        for (int i = 0; i < options.Count; i++)
        {
            var owner = options[i].Key; var card = options[i].Value;
            if (owner == null || card == null) continue;
            if (!UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out var board) || board == null) continue;
            PlayerItemPreview found = null;
            foreach (var pv in board.GetComponentsInChildren<PlayerItemPreview>(true))
                if (pv != null && ReferenceEquals(pv.Card, card)) { found = pv; break; }
            if (found == null) continue;
            var wt = found.GetComponent<WorldTargetable>();
            if (wt == null) wt = found.gameObject.AddComponent<WorldTargetable>();
            wt.targetType = TargetType.Item;
            wt.pickIndex = i;
            wt.enableHoverEffect = false;
            _added.Add(wt);
        }
        if (_added.Count == 0) { Cleanup(); return false; }
        _callback = onPick;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Item }, prompt, sel => Finish(sel != null ? sel.targetIndex : -1));
        return true;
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
        _callback = null;
        foreach (var wt in _added) if (wt != null) { wt.Highlight(false); UnityEngine.Object.Destroy(wt); }
        _added.Clear();
    }
}
