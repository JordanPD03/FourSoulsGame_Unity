using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cartas de Loot con efectos especiales: The Magician (fijar una tirada), Dagaz (elige uno), Ehwaz (reemplazar monstruos),
/// Broken Ankh (reemplazo de muerte) y Bloody Penny (muerte de cualquier jugador). Solo servidor/offline.
/// </summary>
public partial class GameManager
{
    // ---------------------------------------------------------------- The Magician

    /// <summary>"Cambia el resultado de una tirada a un número de tu elección": 'player' elige 1..N para la tirada pendiente de la cadena.</summary>
    internal void BeginRollValuePick(PlayerData player)
    {
        if (player == null) return;
        PickRollLink(player, null, l => BeginChoice(player, ChoiceSetNumber, l.sides, idx =>
        {
            if (idx < 0 || l.state != ChainLinkState.Pending) return;
            l.rollValue = Mathf.Clamp(idx + 1, 1, l.sides);
            l.label = $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
            FireRollValueChanged(l); // p.ej. cambiada a 1: Dad's Lost Coin
        }));
    }

    /// <summary>Libra: la tirada pendiente (se elige cuál si hay varias) pasa a ser 'value'.</summary>
    internal void SetRollTo(PlayerData player, int value)
    {
        if (player == null) return;
        PickRollLink(player, null, l =>
        {
            if (l.state != ChainLinkState.Pending) return;
            l.rollValue = Mathf.Clamp(value, 1, l.sides);
            l.label = $"Tirada: {l.rollValue}";
            OnChainRollChanged?.Invoke(l.id, l.rollValue, false);
            FireRollValueChanged(l);
        });
    }

    // ---------------------------------------------------------------- Dagaz

    /// <summary>"Elige uno": destruir una maldición (aún no existen: opción en gris) o prevenir el próximo daño a un jugador este turno.</summary>
    internal void BeginDagaz(PlayerData player)
    {
        if (player == null) return;
        BeginChoice(player, ChoiceSetDagaz, AnyCurseInPlay() ? 1 : 0, idx =>
        {
            if (idx == 0) { BeginDestroyCurse(player); return; }
            if (idx != 1) return;
            var list = new List<PlayerData>();
            foreach (var p in players) if (p != null && p.health > 0) list.Add(p);
            if (list.Count == 0) return;
            BeginPlayerPick(player, list, i =>
            {
                if (i >= 0 && i < list.Count) AddDamagePrevention(list[i], 1); // "previene el próximo 1 de daño"
            }, 5);
        });
    }

    // ---------------------------------------------------------------- Ehwaz

    /// <summary>Cada monstruo que no está siendo atacado va al descarte y se repone con la cima del mazo de monstruos.</summary>
    internal void ReplaceAllMonstersNotInCombat()
    {
        var mgr = MonsterSlotManager.Instance;
        if (mgr == null || NetworkPrototypeHelper.IsRemoteClient) return;
        foreach (var slot in new List<MonsterSlot>(mgr.GetAllSlots()))
        {
            if (slot == null || !slot.HasMonster()) continue;
            if (isInCombat && slot == combatSlot) continue;
            ReplaceMonsterInSlot(mgr, slot);
        }
    }

    // ---------------------------------------------------------------- Bloody Penny

    /// <summary>Murió un jugador: los objetos de CUALQUIER jugador (incluido el muerto) con ese disparador entran en la cadena.</summary>
    private void FireAnyPlayerDeathTriggers()
    {
        if (NetworkPrototypeHelper.IsRemoteClient || players == null) return;
        foreach (var p in new List<PlayerData>(players))
            if (p != null) FireTrigger(TriggerEvent.OnAnyPlayerDeath, p);
    }

    // ---------------------------------------------------------------- Broken Ankh

    private int _noDeathReplacement;
    private bool _turnAbortRequested;

    /// <summary>
    /// "Cuando fueras a morir...": si el jugador tiene un objeto con ese disparador, el daño letal se RETIENE y el efecto entra en la cadena;
    /// al resolver decide el daño final (ctx.applyGain). Devuelve true si retuvo el daño.
    /// </summary>
    private bool TryBeginDeathReplacement(PlayerData player, int damage)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null || damage <= 0) return false;
        bool eligible = false;
        foreach (var item in player.passiveItems)
        {
            if (item == null || item.passiveTriggers == null) continue;
            foreach (var t in item.passiveTriggers)
                if (t != null && t.trigger == TriggerEvent.OnWouldDie && t.replacesGain && !(t.oncePerTurn && item.triggerSpent)) eligible = true;
        }
        if (!eligible) return false;

        _pendingDamageReplacements++;
        int epoch = _replacementEpoch;
        bool applied = false;
        var ctx = new TriggerContext { amount = damage };
        ctx.applyGain = final =>
        {
            if (applied) return;
            applied = true;
            if (epoch != _replacementEpoch) return; // se abortó (The Fool / Broken Ankh 6): el daño retenido ya no se aplica
            _pendingDamageReplacements = Mathf.Max(0, _pendingDamageReplacements - 1);
            if (final <= 0) return;
            _noDamageReplacement++; _noDeathReplacement++;
            try { ChangePlayerHealth(player, -final, preventable: false); }
            finally { _noDamageReplacement = Mathf.Max(0, _noDamageReplacement - 1); _noDeathReplacement = Mathf.Max(0, _noDeathReplacement - 1); }
        };
        if (!FireTrigger(TriggerEvent.OnWouldDie, player, ctx, onlyReplacing: true))
        {
            ctx.applyGain(damage); // no se pudo apilar: muere normalmente
            return true;
        }
        StartCoroutine(ApplyReplacedGainFallback(ctx, damage, 150f));
        return true;
    }

    /// <summary>Broken Ankh con 6: si es el turno de 'player', se cancela todo lo que no se resolvió y el turno termina (se cura al terminarlo).</summary>
    internal void CancelEverythingAndEndTurn(PlayerData player)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || player == null || GetCurrentPlayer() != player) return;
        // El turno ya está terminando (efectos de "al final del turno", p.ej. Plan C): no se vuelve a terminar, o el siguiente jugador perdería su turno
        if (_endTurnTriggersFired || _endOfTurnResolving) { Debug.Log($"[GameManager] {player.playerName}: el turno ya está terminando, no se termina otra vez"); return; }
        _turnAbortRequested = true;
        // Lo retenido (daño/muerte/ganancia a la espera de una tirada) se cancela junto con la cadena: sin esto el turno se quedaba esperando una tirada que ya no existe
        _replacementEpoch++;
        _pendingDamageReplacements = 0;
        Chain.CancelAllPending(Chain.CurrentLink);
        StartCoroutine(TurnAbortRoutine());
    }

    private IEnumerator TurnAbortRoutine()
    {
        yield return null;
        float waited = 0f;
        while ((Chain.IsRunning || (_pendingDamageReplacements > 0 || _abaddonPending > 0) || IsCardDecisionOpen) && waited < GameClock.NoLimit)
        {
            waited += GameClock.DeltaTime;
            yield return null;
        }
        if (isInCombat) EndCombat(monsterDefeated: false, playerDefeated: false);
        _turnAbortRequested = false;
        // Lo que dejó la cadena (consulta de "¿pasar de habitación?", reposición de monstruos, tesoros volando, descartes por
        // muerte) también hay que esperarlo: antes EndCurrentTurn salía sin hacer nada por eso y el turno no terminaba (Holy Mantle + Boom Fly)
        int serial = _turnSerial;
        waited = 0f;
        while (serial == _turnSerial && waited < GameClock.NoLimit)
        {
            if (IsRoomPromptOpen) CloseRoomPrompt(); // el turno se canceló: no se pregunta si se cambia la habitación
            if (!(Chain.IsRunning || (_pendingDamageReplacements > 0 || _abaddonPending > 0) || IsCardDecisionOpen || MonsterRefillPending || TreasureRevealActive
                  || awaitingLootDiscardSelection || awaitingItemDiscardSelection || _deathPenaltyInProgress || _deckRearrange != null || isInCombat))
            {
                _mustAttackPenaltyChecked = true; // el turno se canceló: los ataques obligatorios no lo bloquean ni se penalizan
                EndCurrentTurn();
                if (serial != _turnSerial) yield break;
                yield return new WaitForSeconds(0.5f); // algo lo retuvo (p.ej. descartar por exceso de mano): se reintenta
                waited += 0.5f;
                continue;
            }
            waited += GameClock.DeltaTime;
            yield return null;
        }
    }
}
