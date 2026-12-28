using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Loot del lote FSP2: Pills! (cancelar Loot tras la tirada, cada otro descarta), ? Card, Get Out of Jail Card, re-rolear un objeto propio.</summary>
public partial class GameManager
{
    /// <summary>Elecciones abiertas mientras se resuelve un eslabón (Pills!: qué Loot cancelar): la cadena espera.</summary>
    private int _resolvePickPending;

    /// <summary>Pills! (1-2): ya resuelta la tirada, 'p' elige un eslabón de esos tipos para cancelar (como Butter Bean).</summary>
    internal void BeginCancelLinkPick(PlayerData p, CardData source, ChainLinkKind[] kinds)
    {
        if (p == null || NetworkPrototypeHelper.IsRemoteClient) return;
        if (!HasCancellableLink(kinds)) { Debug.Log($"[{(source != null ? source.cardName : "Cancelar")}] No hay nada que cancelar"); return; }
        _resolvePickPending++;
        bool done = false;
        RequestTargetFor(p, source, new HashSet<TargetType> { TargetType.ChainLink }, sel =>
        {
            if (done) return;
            done = true;
            _resolvePickPending = Mathf.Max(0, _resolvePickPending - 1);
            if (sel == null || sel.targetType != TargetType.ChainLink) return;
            if (!CancelChainLink(sel.targetLinkId, kinds)) Debug.Log("[Cancelar] Ese eslabón ya no se puede cancelar");
        });
    }

    /// <summary>Pills!: cada otro jugador (en orden de turno) descarta N cartas de Loot, de a uno.</summary>
    internal void BeginEachOtherDiscardLoot(PlayerData p, int count)
    {
        if (p == null || count <= 0 || NetworkPrototypeHelper.IsRemoteClient) return;
        StartCoroutine(Busy(EachOtherDiscardRoutine(p, count)));
    }

    private IEnumerator EachOtherDiscardRoutine(PlayerData p, int count)
    {
        foreach (var o in PlayersInTurnOrder())
        {
            if (o == null || o == p || o.health <= 0 || LootInHand(o).Count == 0) continue;
            yield return DiscardLootCountRoutine(o, count);
        }
    }

    /// <summary>¿Tiene 'p' algún objeto propio que se pueda re-rolear?</summary>
    internal bool HasOwnRerollTarget(PlayerData p) => p != null && AllDestroyableItems().Exists(kv => kv.Key == p);
}
