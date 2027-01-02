using System.Collections.Generic;
using UnityEngine;

/// <summary>Tesoros del lote G2: 9 Volt (recargar hasta N objetos propios) y Fruitcake (mismo resultado dos veces seguidas).</summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- 9 Volt

    /// <summary>¿'p' tiene algún objeto activo propio gastado (que se pueda recargar)?</summary>
    internal bool HasOwnSpentItem(PlayerData p)
    {
        if (p == null || p.activeItems == null || p.health <= 0) return false;
        foreach (var item in p.activeItems)
            if (item != null && !item.isPassive && !item.isReady && item.cardType != CardType.Soul && !item.rechargeOnlyBySelf) return true;
        return false;
    }

    /// <summary>9 Volt: el dueño elige, uno por uno, hasta 'remaining' objetos propios gastados para recargarlos (clic derecho: ninguno más).</summary>
    internal void BeginRechargeOwnUpTo(PlayerData player, int remaining)
    {
        if (player == null || remaining <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        var options = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var item in player.activeItems)
            if (item != null && !item.isPassive && !item.isReady && item.cardType != CardType.Soul && !item.rechargeOnlyBySelf) options.Add(new KeyValuePair<PlayerData, CardData>(player, item));
        if (options.Count == 0) return;
        BeginItemPick(player, options, index =>
        {
            if (index < 0 || index >= options.Count) return; // no quiso recargar más
            var item = options[index].Value;
            if (item != null && !item.isReady && player.activeItems.Contains(item))
            {
                item.isReady = true;
                OnItemRecharged?.Invoke(player, item);
                RefreshBoardItems(player);
                OnItemsChanged?.Invoke(player);
            }
            BeginRechargeOwnUpTo(player, remaining - 1);
        }, kind: 1);
    }

    // ---------------------------------------------------------------- Fruitcake

    // Último resultado de cada jugador en el turno actual (para "el mismo resultado dos veces seguidas en un mismo turno")
    private readonly Dictionary<int, int> _lastRollThisTurn = new Dictionary<int, int>();
    private int _lastRollTurnSerial = -1;

    /// <summary>Se hizo una tirada: si 'roller' repite el resultado de su tirada anterior en este turno, se disparan los "recarga esto" (Fruitcake).</summary>
    private void TrackSameRollTwice(PlayerData roller, int value)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || roller == null) return;
        if (_lastRollTurnSerial != _turnSerial) { _lastRollThisTurn.Clear(); _lastRollTurnSerial = _turnSerial; }
        bool same = _lastRollThisTurn.TryGetValue(roller.playerId, out var prev) && prev == value;
        _lastRollThisTurn[roller.playerId] = value;
        if (!same) return;
        Debug.Log($"[Fruitcake] {roller.playerName} tiró {value} dos veces seguidas");
        foreach (var p in PlayersInTurnOrder())
            if (p != null) FireTrigger(TriggerEvent.OnSameRollTwice, p, new TriggerContext { amount = value, roller = roller });
    }
}
