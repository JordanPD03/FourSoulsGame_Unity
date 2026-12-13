using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Monstruos especiales: eventos (se resuelven al revelarse), maldiciones (se dan a un jugador al revelarse), efectos globales de
/// monstruos en un espacio atacable (benditos/malditos) y efectos al morir. Solo servidor/offline.
/// </summary>
public partial class GameManager
{
    /// <summary>Servidor: el stat de dado de un monstruo cambió (buff temporal). El bridge lo replica a los clientes.</summary>
    public event Action<CardData> OnMonsterDiceChanged;

    /// <summary>true mientras se llenan los espacios iniciales: ahí los eventos/maldiciones no se resuelven (van al fondo del mazo).</summary>
    public bool RevealingInitialSlots { get; set; }

    // ---------------------------------------------------------------- Revelar la cima del mazo de monstruos

    /// <summary>
    /// Revela cartas del mazo de monstruos hasta salir un monstruo de combate, sin resolver eventos/maldiciones. Solo se usa en el llenado
    /// inicial (se apartan y vuelven al mazo) o sin jugador activo (vuelven al mazo); en partida se usa DrawRawMonster y la carta se coloca.
    /// </summary>
    internal CardData RevealMonsterCard()
    {
        if (NetworkPrototypeHelper.IsRemoteClient)
        {
            // El cliente nunca resuelve eventos (lo hace el servidor); en el llenado inicial salta los especiales igual que el servidor
            for (int guard = 0; guard < 40; guard++)
            {
                var cc = DrawCard(DeckType.Monster, null);
                if (cc == null || cc.monsterKind == MonsterKind.Normal || !RevealingInitialSlots) return cc;
                _heldSpecialMonsters.Add(cc);
            }
            return null;
        }
        for (int guard = 0; guard < 40; guard++)
        {
            var c = DrawCard(DeckType.Monster, null);
            if (c == null) return null;
            if (c.monsterKind == MonsterKind.Normal) return c;
            if (RevealingInitialSlots) { _heldSpecialMonsters.Add(c); continue; } // al iniciar la partida no pueden salir: se apartan y vuelven al mazo después
            // fuera del llenado inicial (sin jugador activo): vuelve al mazo en un lugar al azar
            var dk = GetDeck(DeckType.Monster); dk.Insert(UnityEngine.Random.Range(0, dk.Count + 1), c); ReturnHeldSpecialMonsters(); return null;
        }
        return null;
    }

    internal int _specialsInProgress;

    /// <summary>Roba la carta superior del mazo de monstruos tal cual (sea monstruo, evento o maldición).</summary>
    internal CardData DrawRawMonster() => DrawCard(DeckType.Monster, null);

    private ChainLink BuildSpecialLink(CardData c, PlayerData active)
    {
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = active, card = c, label = c.cardName };
        if (c.monsterKind == MonsterKind.Event)
        {
            link.resolve = () =>
            {
                if (c.onRevealEffects != null)
                    foreach (var fx in c.onRevealEffects) fx?.Execute(active, c, this, null);
                return true;
            };
        }
        else
        {
            link.resolve = () =>
            {
                var options = new List<PlayerData>();
                foreach (var p in players) if (p != null && p.health > 0) options.Add(p);
                if (options.Count == 0) options.Add(active);
                BeginPlayerPick(active, options, i => GiveCurse(i >= 0 && i < options.Count ? options[i] : active, c), 15);
                return true;
            };
        }
        return link;
    }

    private IEnumerator WaitChainIdle(bool waitSpecials)
    {
        yield return null;
        int idleFrames = 0;
        while (idleFrames < 3) // sin límite de tiempo (pruebas)
        {
            bool busy = Chain.IsRunning || Chain.IsResolving || IsCardDecisionOpen || _rollsInFlight > 0 || (waitSpecials && _specialsInProgress > 0);
            idleFrames = busy ? 0 : idleFrames + 1;
            yield return null;
        }
    }

    /// <summary>
    /// Un evento/maldición ya está colocado sobre 'slot' (como base si el espacio estaba vacío al reponerlo, o encima si salió de un ataque al mazo):
    /// hace su efecto en la cadena y, al terminar, sale del espacio (el evento va al descarte; la maldición ya pasó a un jugador).
    /// </summary>
    internal void ResolvePlacedSpecial(MonsterSlot slot, CardData card, PlayerData active, bool overlay, bool fromDeckAttack)
    {
        StartCoroutine(PlacedSpecialRoutine(slot, card, active, overlay, fromDeckAttack));
    }

    private IEnumerator PlacedSpecialRoutine(MonsterSlot slot, CardData card, PlayerData active, bool overlay, bool fromDeckAttack)
    {
        _specialsInProgress++;
        yield return new WaitForSeconds(0.9f); // se ve la carta colocada antes de que haga su efecto
        if (active == null) active = GetCurrentPlayer();
        PushChainLink(BuildSpecialLink(card, active));
        yield return StartCoroutine(WaitChainIdle(false));
        yield return new WaitForSeconds(0.3f);

        // Sale del espacio
        if (slot != null && slot.CurrentMonster == card)
        {
            if (overlay) slot.RemoveTopMonsterOnly(); else slot.ClearMonster();
        }
        if (card.monsterKind == MonsterKind.Event || !AnyHolds(card)) DiscardMonster(card, slot != null ? slot.transform.position : Vector3.zero);
        if (slot != null) NotifyMonsterSlotContentChanged(slot);
        if (slot != null && !slot.HasMonster() && MonsterSlotManager.Instance != null)
        {
            MonsterSlotManager.Instance.DrawMonsterToSlot(slot);
            NotifyMonsterSlotContentChanged(slot); // el monstruo repuesto también debe llegar a los demás jugadores
        }
        _specialsInProgress--;

        // Un evento revelado por un ataque al mazo gasta ese ataque: termina aquí (solo se puede atacar otra vez si el efecto lo concede)
        if (fromDeckAttack)
        {
            awaitingDeckOverlayPlacement = false; pendingDeckOverlayPlayer = null; pendingDeckOverlayMonster = null;
        }
    }

    private bool AnyHolds(CardData c)
    {
        foreach (var p in players) if (p != null && (p.passiveItems.Contains(c) || p.activeItems.Contains(c))) return true;
        return false;
    }

    /// <summary>Espera a que la cadena y cualquier decisión pendiente terminen y entonces ejecuta 'then'.</summary>
    internal void RunWhenChainIdle(Action then)
    {
        StartCoroutine(RunWhenChainIdleRoutine(then));
    }

    private IEnumerator RunWhenChainIdleRoutine(Action then)
    {
        yield return null;
        int idleFrames = 0;
        while (idleFrames < 3) // sin límite de tiempo (pruebas)
        {
            bool busy = Chain.IsRunning || Chain.IsResolving || IsCardDecisionOpen || _rollsInFlight > 0 || _specialsInProgress > 0 || _roomPrompt != null; // _roomPrompt: la pregunta de pasar de habitación se responde antes de reponer
            idleFrames = busy ? 0 : idleFrames + 1;
            yield return null;
        }
        yield return new WaitForSeconds(0.4f); // pausa para ver el resultado antes de revelar la siguiente
        then?.Invoke();
    }

    // Eventos/maldiciones reveladas al llenar los espacios iniciales: se apartan y se devuelven al mazo (en posiciones al azar) al terminar
    private readonly List<CardData> _heldSpecialMonsters = new List<CardData>();

    internal void ReturnHeldSpecialMonsters()
    {
        if (_heldSpecialMonsters.Count == 0) return;
        var deck = GetDeck(DeckType.Monster);
        foreach (var c in _heldSpecialMonsters) deck.Insert(UnityEngine.Random.Range(0, deck.Count + 1), c);
        _heldSpecialMonsters.Clear();
    }

    // ---------------------------------------------------------------- Maldiciones

    internal static bool IsCurse(CardData c) => c != null && c.cardType == CardType.Monster && c.monsterKind == MonsterKind.Curse;

    /// <summary>La maldición pasa a 'target': queda en su tablero como un objeto eterno pasivo (no se puede perder salvo muriendo o con Dagaz).</summary>
    internal void GiveCurse(PlayerData target, CardData curse)
    {
        if (target == null || curse == null) return;
        curse.isPassive = true;
        curse.isEternal = true;
        GrantLootAsItem(target, curse);
    }

    internal bool AnyCurseInPlay()
    {
        foreach (var p in players) if (p != null && CursesOf(p).Count > 0) return true;
        return false;
    }

    private static List<CardData> CursesOf(PlayerData p)
    {
        var list = new List<CardData>();
        if (p == null) return list;
        foreach (var c in p.passiveItems) if (IsCurse(c)) list.Add(c);
        foreach (var c in p.activeItems) if (IsCurse(c)) list.Add(c);
        return list;
    }

    /// <summary>La maldición se destruye: sale del tablero de 'owner' y va al descarte de monstruos.</summary>
    internal void DestroyCurse(PlayerData owner, CardData curse)
    {
        if (owner == null || curse == null) return;
        Vector3 pos = Vector3.zero;
        PlayerBoardDisplay board = null;
        if (UIRegistry.Instance != null && UIRegistry.Instance.TryGetPlayerBoard(owner.playerId, out var b) && b != null)
        {
            board = b;
            pos = GetItemWorldPositionBeforeRemoval(board, curse);
        }
        if (!owner.passiveItems.Remove(curse)) owner.activeItems.Remove(curse);
        if (board != null) board.ForceRefreshItems();
        SuppressDiscardVisuals(CardType.Monster);
        monsterDiscard.Add(curse);
        OnCardDiscarded?.Invoke(owner, curse);
        OnDeathPenaltyItemDiscarded?.Invoke(owner, curse, pos); // espejo de red: lo saca de la lista en los demás procesos
        AnimateItemToDiscard(curse, owner, pos);
    }

    /// <summary>Tras pagar las penalizaciones de muerte, las maldiciones del jugador se destruyen.</summary>
    internal void DestroyAllCursesOf(PlayerData p)
    {
        foreach (var c in CursesOf(p)) DestroyCurse(p, c);
    }

    /// <summary>Dagaz (opción 1): elige una maldición en juego (en el tablero) y se destruye.</summary>
    internal void BeginDestroyCurse(PlayerData chooser)
    {
        var options = new List<KeyValuePair<PlayerData, CardData>>();
        foreach (var p in players) foreach (var c in CursesOf(p)) options.Add(new KeyValuePair<PlayerData, CardData>(p, c));
        if (options.Count == 0) return;
        BeginItemPick(chooser, options, i => { if (i >= 0 && i < options.Count) DestroyCurse(options[i].Key, options[i].Value); }, 16);
    }

    // ---------------------------------------------------------------- Devil Deal

    internal void BeginDevilDeal(PlayerData player, CardData card = null)
    {
        if (player == null) return;
        BeginChoice(player, ChoiceSetDevilDeal, 0, idx =>
        {
            // El daño entra en la cadena como su propio eslabón: se puede responder (p.ej. prevenirlo con Loot) antes de recibirlo
            if (idx == 1)
            {
                GiveLootCards(player, 2);
                PushDevilDealDamage(player, card, 1, null);
            }
            else if (idx == 2)
            {
                PushDevilDealDamage(player, card, 2, () => GrantGuppyItem(player));
            }
            // 0 (o sin respuesta): solo se descarta (el evento ya va al descarte al resolverse)
        });
    }

    private void PushDevilDealDamage(PlayerData player, CardData card, int damage, Action after)
    {
        var link = new ChainLink
        {
            kind = ChainLinkKind.Trigger, owner = player, card = card,
            label = $"{(card != null ? card.cardName : "Devil Deal")}: recibe {damage} de daño"
        };
        link.resolve = () =>
        {
            ChangePlayerHealth(player, -damage);
            after?.Invoke();
            return true;
        };
        PushChainLink(link);
    }

    /// <summary>"Busca un objeto de Guppy en el mazo de Tesoros, gánalo, luego mezcla el mazo."</summary>
    private void GrantGuppyItem(PlayerData player)
    {
        int idx = treasureDeck.FindIndex(c => c != null && c.isGuppy);
        if (idx < 0) { Debug.Log("[DevilDeal] No hay objetos de Guppy en el mazo de Tesoros."); ShuffleDeck(treasureDeck); return; }
        var guppy = treasureDeck[idx];
        treasureDeck.RemoveAt(idx);
        ShuffleDeck(treasureDeck);
        treasureDeck.Add(guppy); // la cima del mazo de Tesoros es el final
        GrantTreasureToPlayer(player);
    }

    // ---------------------------------------------------------------- Efectos globales de monstruos (espacio atacable)

    /// <summary>Cada monstruo visible (el de arriba de cada espacio) con un disparador 'ev' que coincida apila su efecto en la cadena.</summary>
    /// <summary>El monstruo de arriba de cada espacio en este momento.</summary>
    internal List<CardData> VisibleMonsters()
    {
        var list = new List<CardData>();
        if (MonsterSlotManager.Instance == null) return list;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            var m = slot != null ? slot.CurrentMonster : null;
            if (m != null) list.Add(m);
        }
        return list;
    }

    /// <summary>'monsters' = los que reaccionan (null = los visibles ahora).</summary>
    internal void FireMonsterGlobalTriggers(TriggerEvent ev, PlayerData subject, TriggerContext ctx, List<CardData> monsters = null)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || MonsterSlotManager.Instance == null) return;
        if (subject == null) subject = GetCurrentPlayer(); // tirada sin dueño declarado (algunas cartas de Loot/Tesoro): se asume el jugador activo
        foreach (var m in monsters ?? VisibleMonsters())
        {
            if (m == null || m.passiveTriggers == null || m.monsterKind != MonsterKind.Normal) continue;
            foreach (var trig in m.passiveTriggers)
            {
                if (trig == null || trig.trigger != ev || trig.effects == null || trig.effects.Count == 0) continue;
                if (trig.rollValueFilter > 0 && (ctx == null || ctx.amount != trig.rollValueFilter)) continue;
                if (trig.attackRollOnly && (ctx == null || !ctx.isAttackRoll)) continue;
                var captured = trig; var monster = m;
                var context = ctx ?? new TriggerContext();
                var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = subject, card = monster, label = string.IsNullOrEmpty(trig.description) ? monster.cardName : trig.description };
                link.resolve = () =>
                {
                    OnPassiveItemTriggered?.Invoke(subject, monster); // aviso con la carta para todos (aunque nadie pueda responder en la cadena)
                    var prev = CurrentTrigger;
                    CurrentTrigger = context;
                    try { foreach (var fx in captured.effects) fx?.Execute(subject, monster, this, null); }
                    finally { CurrentTrigger = prev; }
                    return true;
                };
                PushChainLink(link);
            }
        }
    }

    /// <summary>La tirada ya se resolvió (y, si era de ataque, su daño ya se aplicó): ahora reaccionan los monstruos con efecto global.</summary>
    private IEnumerator FireRollGlobalsAfterResolution(PlayerData roller, int value, bool attackRoll, List<CardData> monsters = null)
    {
        int serial = _turnSerial;
        yield return null;
        yield return null;
        // Esperar a que la cadena y cualquier interacción pendiente terminen, y a que el combate aplique el resultado
        while (((_chain != null && _chain.ResolutionHold != null && _chain.ResolutionHold()) || (attackRoll && (combatIsRolling || _pvpRolling))))
        {
            yield return null;
        }
        if (attackRoll) yield return new WaitForSeconds(0.9f); // el daño al monstruo/jugador se anima antes de que reaccione el siguiente efecto
        if (serial != _turnSerial) yield break; // el turno ya terminó (p.ej. murió y pagó penalizaciones): el efecto "hasta el final del turno" no pasa al siguiente
        FireMonsterGlobalTriggers(TriggerEvent.OnAnyRoll, roller, new TriggerContext { amount = value, isAttackRoll = attackRoll }, monsters);
    }

    // ---------------------------------------------------------------- Efectos al morir

    /// <summary>Un monstruo murió: sus efectos "cuando esto muera" entran en la cadena (quien lo derrotó es el dueño).</summary>
    internal void FireMonsterDeathEffects(CardData monster, PlayerData killer)
    {
        if (NetworkPrototypeHelper.IsRemoteClient || monster == null || monster.onDeathEffects == null || monster.onDeathEffects.Count == 0) return;
        var owner = killer ?? GetCurrentPlayer();
        var link = new ChainLink { kind = ChainLinkKind.Trigger, owner = owner, card = monster, label = monster.cardName };
        link.resolve = () =>
        {
            OnPassiveItemTriggered?.Invoke(owner, monster);
            foreach (var fx in monster.onDeathEffects) fx?.Execute(owner, monster, this, null);
            return true;
        };
        PushChainLink(link);
    }

    // ---------------------------------------------------------------- Buffs temporales a monstruos

    private readonly List<KeyValuePair<CardData, int>> _pendingTempDiceBuffs = new List<KeyValuePair<CardData, int>>();

    /// <summary>Cada monstruo visible gana +ataque / +dado hasta el final del turno.</summary>
    internal void ApplyTempBuffToAllMonsters(int attackDelta, int diceDelta)
    {
        if (MonsterSlotManager.Instance == null) return;
        foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
        {
            var m = slot != null ? slot.CurrentMonster : null;
            if (m == null) continue;
            if (attackDelta != 0) ApplyTemporaryAttackBuff(TargetSelection.ForMonster(m), attackDelta);
            if (diceDelta != 0)
            {
                m.diceRequirement += diceDelta;
                _pendingTempDiceBuffs.Add(new KeyValuePair<CardData, int>(m, diceDelta));
                slot.UpdateDiceDisplay();
                OnMonsterDiceChanged?.Invoke(m);
            }
        }
    }

    private void RevertTempDiceBuffs()
    {
        if (_pendingTempDiceBuffs.Count == 0) return;
        foreach (var kv in _pendingTempDiceBuffs)
        {
            if (kv.Key == null) continue;
            kv.Key.diceRequirement -= kv.Value;
            if (MonsterSlotManager.Instance != null)
                foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
                    if (slot != null && slot.HasMonster() && slot.GetMonsterData() == kv.Key) slot.UpdateDiceDisplay();
            OnMonsterDiceChanged?.Invoke(kv.Key);
        }
        _pendingTempDiceBuffs.Clear();
    }

    internal void Network_MirrorMonsterDiceChanged(CardData monster, int newDice)
    {
        if (monster == null) return;
        monster.diceRequirement = newDice;
        if (MonsterSlotManager.Instance != null)
            foreach (var slot in MonsterSlotManager.Instance.GetAllSlots())
                if (slot != null && slot.HasMonster() && slot.GetMonsterData() == monster) slot.UpdateDiceDisplay();
    }

    // ---------------------------------------------------------------- Fin de turno (maldiciones)

    private bool _endTurnTriggersFired;

    /// <summary>Al terminar el turno: los efectos de "al final de tu turno" entran en la cadena y el turno espera a que se resuelvan. Devuelve true si hay que esperar.</summary>
    private bool FireEndOfTurnTriggersAndWait(PlayerData ending)
    {
        if (_endTurnTriggersFired || NetworkPrototypeHelper.IsRemoteClient || ending == null) return false;
        _endTurnTriggersFired = true;
        if (!FireTrigger(TriggerEvent.OnEndOfTurn, ending)) return false;
        StartCoroutine(EndTurnWhenChainIdle());
        return true;
    }

    private IEnumerator EndTurnWhenChainIdle()
    {
        yield return null;
        while ((Chain.IsRunning || Chain.IsResolving || (_chain != null && _chain.ResolutionHold != null && _chain.ResolutionHold())))
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.2f);
        EndCurrentTurn();
    }
}
