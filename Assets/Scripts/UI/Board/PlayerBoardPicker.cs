using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Selección de UN jugador directamente en el tablero (su carta de personaje resalta con el borde verde pulsante), apoyada en el
/// TargetingManager. Solo valen los jugadores de 'options'; otro clic se ignora. Clic derecho / Esc = no elegir.
/// </summary>
public static class PlayerBoardPicker
{
    private static List<PlayerData> _options;
    private static Action<int> _callback;
    private static string _prompt;

    public static bool IsActive => _callback != null;

    public static bool Begin(List<PlayerData> options, string prompt, Action<int> onPick)
    {
        CancelIfActive();
        if (options == null || options.Count == 0 || TargetingManager.Instance == null) return false;
        _options = options; _callback = onPick; _prompt = prompt;
        TargetingManager.OnTargetingUserCanceled += HandleUserCanceled;
        Start();
        return true;
    }

    private static void Start()
    {
        var opts = _options;
        TargetingManager.Instance.WorldTargetFilter = w => w != null && w.targetType != TargetType.Player || (opts != null && opts.Exists(p => p != null && w != null && p.playerId == w.playerIndex));
        TargetingManager.Instance.BeginTargeting(new[] { TargetType.Player }, _prompt, sel =>
        {
            int idx = sel != null && sel.targetPlayer != null ? _options.FindIndex(p => p != null && p.playerId == sel.targetPlayer.playerId) : -1;
            if (idx < 0 && sel != null && sel.targetPlayer != null) { if (_callback != null) Start(); return; } // jugador no válido: se sigue eligiendo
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
        _callback = null; _options = null;
    }
}
